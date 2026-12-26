using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Refreshes the stored rows of enrolled, non-vanished channels and their non-vanished videos, each row by its
/// own clock, before the retention clocks delete them. BatchGetStats work first (finished videos only: a stats
/// reading on a tracked video belongs to tracking's settle path), then Shared work: channels through
/// <see cref="ChannelVanishRule"/>, then video flags and text. A row is due once its clock is strictly older than
/// <see cref="CutoffFor"/>. A stop code ends only its own bucket's work. The sweep never writes an outcome and
/// never counts a miss except through the vanish rule.
/// </summary>
public sealed partial class ExistenceSweepStep(
    ApplicationDbContext db,
    IPublicChannelDataSource dataSource,
    ChannelVanishRule vanishRule,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider,
    ILogger<ExistenceSweepStep> logger) : ICollectorStep
{
    public const int ItemsPerCall = 50;

    public string Name => CollectorStepNames.ExistenceSweep;

    /// <summary>The one definition of the sweep's cutoff: a clock strictly older than this is due. The status
    /// report's existence backlog must use the same instant.</summary>
    public static DateTimeOffset CutoffFor(DateTimeOffset now, TrackingThresholds t) => now.AddDays(-t.ExistenceRecheckDays);

    async Task<StepOutcome> ICollectorStep.RunAsync(CancellationToken ct) => (await RunAsync(ct)).ToOutcome();

    public Task<ExistenceSweepRunResult> RunAsync(CancellationToken ct) => RunAsync(dataSource.Source, ct);

    /// <summary>Sweeps the rows stored under <paramref name="rowSource"/> through the one client (slice 8 plan, 4.2).</summary>
    public async Task<ExistenceSweepRunResult> RunAsync(DataSource rowSource, CancellationToken ct)
    {
        var state = new SweepState(timeProvider.GetUtcNow(), options.CurrentValue.Tracking.ToThresholds(), rowSource);
        db.ChangeTracker.Clear();

        await SweepStatsAsync(state, ct);
        await SweepChannelsAsync(state, ct);
        if (state.SharedStop is null)
        {
            await SweepDetailsAsync(state, ct);
        }

        var result = state.Result();
        logger.LogInformation("Existence sweep for {Source}: {Refreshed} videos refreshed, {Omitted} omitted, {Failed} failed, {Details} details "
            + "refreshed, channels {Seen} seen / {Misses} misses counted / {Vanished} vanished / {SaveFailures} save failures; "
            + "stats stopped by {StatsStop}, Shared stopped by {SharedStop}", rowSource, result.VideosRefreshed, result.VideosOmitted,
            result.VideosFailed, result.DetailsRefreshed, result.ChannelsSeen, result.ChannelMissesCounted, result.ChannelsVanished,
            result.ChannelSaveFailures, result.StatsStopCode ?? "nothing", result.SharedStopCode ?? "nothing");
        return result;
    }

    /// <summary>Channels the sweep works on: enrolled at some point, not vanished, same source.</summary>
    private IQueryable<Guid> EligibleChannelIds(SweepState s) => db.CohortChannels
        .Where(c => c.EnrolledAt != null && c.Status != CohortStatus.Vanished && c.Source == s.Source)
        .Select(c => c.Id);

    /// <summary>One save for the batch; if it throws, each video is re-staged from the answer in hand and saved
    /// alone, so one bad row can't cost the rest. Tallies count only what was saved.</summary>
    private async Task SaveWithFallbackAsync(SweepState s, IReadOnlyList<string> videoIds,
        Func<IReadOnlyList<string>, CancellationToken, Task<Tally>> stage, string what, CancellationToken ct)
    {
        if (await TrySaveAsync(s, videoIds, stage, ct))
        {
            return;
        }

        logger.LogWarning("Existence sweep {What} save failed for a batch of {Count}; saving each alone", what, videoIds.Count);
        foreach (var id in videoIds)
        {
            if (!await TrySaveAsync(s, [id], stage, ct))
            {
                logger.LogError("Existence sweep {What} could not be saved for {VideoId}; retried next run", what, TrackingStep.LoggedKey(s.Source, id));
            }
        }
    }

    private async Task<bool> TrySaveAsync(SweepState s, IReadOnlyList<string> videoIds,
        Func<IReadOnlyList<string>, CancellationToken, Task<Tally>> stage, CancellationToken ct)
    {
        try
        {
            var tally = await stage(videoIds, ct);
            await db.SaveChangesAsync(ct);
            s.Totals.Add(tally);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Existence sweep save of {Count} videos failed", videoIds.Count);
            return false;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Per-run state: one clock reading for every decision, the cutoff, the stops and the tallies.</summary>
    private sealed class SweepState(DateTimeOffset now, TrackingThresholds thresholds, DataSource source)
    {
        public DateTimeOffset Now { get; } = now;
        public DateOnly Today { get; } = QuotaDay.For(now);
        public DateTimeOffset Cutoff { get; } = CutoffFor(now, thresholds);
        public TrackingThresholds T { get; } = thresholds;
        public DataSource Source { get; } = source;
        public string? StatsStop { get; set; }
        public string? SharedStop { get; set; }
        public int ChecksDue { get; set; }
        public int ChecksAnswered { get; set; }
        public Tally Totals { get; } = new();

        public ExistenceSweepRunResult Result() => new(Totals.VideosRefreshed, Totals.VideosOmitted, Totals.VideosFailed,
            Totals.DetailsRefreshed, Totals.ChannelsSeen, Totals.ChannelMissesCounted, Totals.ChannelsVanished,
            Totals.ChannelSaveFailures, StatsStop, SharedStop)
        {
            ChecksDue = ChecksDue,
            ChecksAnswered = ChecksAnswered,
        };
    }

    /// <summary>Counts staged for one save; added to the run totals only once that save succeeds.</summary>
    private sealed class Tally
    {
        public int VideosRefreshed { get; set; }
        public int VideosOmitted { get; set; }
        public int VideosFailed { get; set; }
        public int DetailsRefreshed { get; set; }
        public int ChannelsSeen { get; set; }
        public int ChannelMissesCounted { get; set; }
        public int ChannelsVanished { get; set; }
        public int ChannelSaveFailures { get; set; }

        public void Add(Tally other)
        {
            VideosRefreshed += other.VideosRefreshed;
            VideosOmitted += other.VideosOmitted;
            VideosFailed += other.VideosFailed;
            DetailsRefreshed += other.DetailsRefreshed;
            ChannelsSeen += other.ChannelsSeen;
            ChannelMissesCounted += other.ChannelMissesCounted;
            ChannelsVanished += other.ChannelsVanished;
            ChannelSaveFailures += other.ChannelSaveFailures;
        }
    }
}
