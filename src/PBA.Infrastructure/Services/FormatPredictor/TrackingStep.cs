using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The daily tracking run for every enrolled, non-vanished channel: stats reads first (most urgent first),
/// then the Shared-bucket work (confirm checks, pending channel checks, uploads checks with new-video
/// registration, the channel checks those uploads checks queued, missing details), then the deadline settle
/// pass, which makes no API call and always runs. A stop code ends only the bucket it came from. Every batch is
/// saved once; a failed save is retried video by video from the answer already received, so one bad row can't
/// cost the rest of its batch. A failed call is never a miss.
/// </summary>
public sealed partial class TrackingStep(
    ApplicationDbContext db,
    IPublicChannelDataSource dataSource,
    VideoSettler settler,
    ChannelVanishRule vanishRule,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider,
    ILogger<TrackingStep> logger) : ICollectorStep
{
    public const int VideosPerCall = 50;

    public string Name => CollectorStepNames.Tracking;

    async Task<StepOutcome> ICollectorStep.RunAsync(CancellationToken ct) => (await RunAsync(ct)).ToOutcome();

    public Task<TrackingRunResult> RunAsync(CancellationToken ct) => RunAsync(dataSource.Source, ct);

    /// <summary>
    /// Tracks the channels stored under <paramref name="rowSource"/>, reading them through the one client. The owner's
    /// channels (slice 8 plan, 4.2) run under their own source with the cohort's client, so quota stays one budget.
    /// </summary>
    public async Task<TrackingRunResult> RunAsync(DataSource rowSource, CancellationToken ct)
    {
        var settings = options.CurrentValue;
        var run = new RunState(timeProvider.GetUtcNow(), settings.Tracking.ToThresholds(), rowSource,
            settings.Enrolment.MaxUploadPages);
        db.ChangeTracker.Clear();

        await ReadStatsAsync(run, ct);
        await RunSharedAsync(run, ct);
        await SettleDueAsync(run, ct);

        var result = run.Result();
        logger.LogInformation("Tracking run for {Source}: {Readings} readings, {Omitted} omitted, {Confirm} confirm checks, {Misses} misses counted, "
            + "{VideosVanished} videos and {ChannelsVanished} channels vanished, uploads checks {Succeeded} ok / {Failed} failed, "
            + "{Registered} videos registered, {Details} details written, {Outcomes} outcomes written; stats stopped by {StatsStop}, "
            + "Shared stopped by {SharedStop}", rowSource, result.Readings, result.Omitted, result.ConfirmChecks, result.MissesCounted,
            result.VideosVanished, result.ChannelsVanished, result.UploadsChecksSucceeded, result.UploadsChecksFailed,
            result.VideosRegistered, result.DetailsWritten, result.OutcomesWritten, result.StatsStopCode ?? "nothing",
            result.SharedStopCode ?? "nothing");
        return result;
    }

    // Each Shared phase is skipped once any of them records a stop.
    private async Task RunSharedAsync(RunState run, CancellationToken ct)
    {
        Func<RunState, CancellationToken, Task>[] phases =
        [
            ConfirmAsync, CheckChannelsAsync, CheckUploadsAsync, CheckChannelsAsync, FetchDetailsAsync,
        ];
        foreach (var phase in phases)
        {
            if (run.SharedStop is not null)
            {
                return;
            }

            await phase(run, ct);
        }
    }

    /// <summary>Channels tracking works on: enrolled at some point, not vanished, same source.</summary>
    private IQueryable<Guid> EligibleChannelIds(RunState run) => db.CohortChannels
        .Where(c => c.EnrolledAt != null && c.Status != CohortStatus.Vanished && c.Source == run.Source)
        .Select(c => c.Id);

    /// <summary>
    /// One save for the whole batch. If it throws, the tracker is cleared and each key is re-staged from the
    /// answer already in hand and saved alone; a key whose own save fails is logged and skipped. Tallies count
    /// only what was saved.
    /// </summary>
    private async Task SaveWithFallbackAsync<TKey>(RunState run, IReadOnlyList<TKey> keys,
        Func<IReadOnlyList<TKey>, CancellationToken, Task<Tally>> stage, string what, CancellationToken ct)
    {
        if (await TrySaveAsync(run, keys, stage, ct))
        {
            return;
        }

        logger.LogWarning("Tracking {What} save failed for a batch of {Count}; saving each alone", what, keys.Count);
        foreach (var key in keys)
        {
            if (!await TrySaveAsync(run, [key], stage, ct))
            {
                logger.LogError("Tracking {What} could not be saved for {Key}; skipped until the next run", what, LoggedKey(run.Source, key));
            }
        }
    }

    // Slice 8 plan 4.1: an owner's YouTube IDs never reach the logs. A study key is logged as it is.
    internal static object? LoggedKey(DataSource source, object? key) => source.IsOwner() ? "an owner row" : key;

    private async Task<bool> TrySaveAsync<TKey>(RunState run, IReadOnlyList<TKey> keys,
        Func<IReadOnlyList<TKey>, CancellationToken, Task<Tally>> stage, CancellationToken ct)
    {
        try
        {
            var tally = await stage(keys, ct);
            await db.SaveChangesAsync(ct);
            run.Totals.Add(tally);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Tracking save of {Count} keys failed", keys.Count);
            return false;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Per-run state: one clock reading for every decision, the thresholds, the stops and the tallies.</summary>
    private sealed class RunState(DateTimeOffset now, TrackingThresholds thresholds, DataSource source, int maxUploadPages)
    {
        public DateTimeOffset Now { get; } = now;
        public DateOnly Today { get; } = QuotaDay.For(now);
        public TrackingThresholds T { get; } = thresholds;
        public DataSource Source { get; } = source;
        public int MaxUploadPages { get; } = maxUploadPages;
        public string? StatsStop { get; set; }
        public string? SharedStop { get; set; }
        public int ReadingsDue { get; set; }
        public int ReadingsAnswered { get; set; }
        public Tally Totals { get; } = new();

        public TrackingRunResult Result() => new(Totals.Readings, Totals.Omitted, Totals.ConfirmChecks, Totals.MissesCounted,
            Totals.VideosVanished, Totals.ChannelsVanished, Totals.UploadsChecksSucceeded, Totals.UploadsChecksFailed,
            Totals.VideosRegistered, Totals.DetailsWritten, Totals.OutcomesWritten, StatsStop, SharedStop)
        {
            ReadingsDue = ReadingsDue,
            ReadingsAnswered = ReadingsAnswered,
        };
    }

    /// <summary>Counts staged for one save; added to the run totals only once that save succeeds.</summary>
    private sealed class Tally
    {
        public int Readings { get; set; }
        public int Omitted { get; set; }
        public int ConfirmChecks { get; set; }
        public int MissesCounted { get; set; }
        public int VideosVanished { get; set; }
        public int ChannelsVanished { get; set; }
        public int UploadsChecksSucceeded { get; set; }
        public int UploadsChecksFailed { get; set; }
        public int VideosRegistered { get; set; }
        public int DetailsWritten { get; set; }
        public int OutcomesWritten { get; set; }

        public void Add(Tally other)
        {
            Readings += other.Readings;
            Omitted += other.Omitted;
            ConfirmChecks += other.ConfirmChecks;
            MissesCounted += other.MissesCounted;
            VideosVanished += other.VideosVanished;
            ChannelsVanished += other.ChannelsVanished;
            UploadsChecksSucceeded += other.UploadsChecksSucceeded;
            UploadsChecksFailed += other.UploadsChecksFailed;
            VideosRegistered += other.VideosRegistered;
            DetailsWritten += other.DetailsWritten;
            OutcomesWritten += other.OutcomesWritten;
        }
    }
}
