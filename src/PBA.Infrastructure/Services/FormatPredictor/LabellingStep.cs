using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Tags videos with our own format and story type, one call per video. Live sources need DerivedMetricsApproved,
/// because a stored label is derived data; the fixture source uses <see cref="FixtureVideoLabeller"/>, which spends
/// nothing. Each call is recorded and saved before it is made, so a crash can't hide spend or loop on one video, and
/// the daily cap is counted from those records. A failed save clears the change tracker and the run goes on.
/// Logs carry video IDs, codes and counts only: never a title, never model text. Uses no YouTube quota.
/// </summary>
public sealed partial class LabellingStep(
    ApplicationDbContext db,
    IOptionsMonitor<FormatPredictorOptions> options,
    [FromKeyedServices(LabellingStep.FixtureModel)] IVideoLabeller fixtureLabeller,
    LlmVideoLabeller llmLabeller,
    TimeProvider timeProvider,
    ILogger<LabellingStep> logger) : ICollectorStep
{
    public const string FixtureModel = "fixture";

    public string Name => CollectorStepNames.Labelling;

    async Task<StepOutcome> ICollectorStep.RunAsync(CancellationToken ct) => (await RunAsync(ct)).ToOutcome();

    public async Task<LabellingRunResult> RunAsync(CancellationToken ct)
    {
        var result = await RunCoreAsync(ct);
        logger.LogInformation("Labelling run: {Labelled} labelled, {Rejected} rejected answers, {CallFailures} failed calls, "
            + "{Exhausted} exhausted, {SaveFailures} save failures; stopped by {StopCode}", result.Labelled, result.Rejected,
            result.CallFailures, result.Exhausted, result.SaveFailures, result.StopCode ?? "nothing");
        return result;
    }

    private async Task<LabellingRunResult> RunCoreAsync(CancellationToken ct)
    {
        var o = options.CurrentValue;
        var source = (DataSource)o.Source;
        var live = source != DataSource.Fixture;
        if (!o.Labelling.Enabled)
        {
            return LabellingRunResult.Skipped(LabellingRunResult.Disabled);
        }

        if (live && !o.DerivedMetricsApproved)
        {
            return LabellingRunResult.Skipped(LabellingRunResult.NotApproved);
        }

        var formats = await LoadActiveFormatsAsync(ct);
        if (formats.Count == 0)
        {
            return LabellingRunResult.Skipped(LabellingRunResult.NoActiveFormats);
        }

        var system = VideoLabelPrompt.RenderSystem(formats);
        var hash = VideoLabelPrompt.Hash(system);
        if (!await VersionMatchesAsync(source, o.Labelling.LabellerVersion, hash, formats, ct))
        {
            logger.LogWarning("Labelling stopped: labeller version {Version} was first run with a different prompt; "
                + "set a new FormatPredictor:Labelling:LabellerVersion", o.Labelling.LabellerVersion);
            return LabellingRunResult.Skipped(LabellingRunResult.PromptDrift);
        }

        var run = new Run(o.Labelling, source, live, hash, formats, system, timeProvider.GetUtcNow());
        var candidates = await LoadCandidatesAsync(run, ct);
        run.Awaiting = candidates.Count;
        foreach (var candidate in candidates)
        {
            if (await StopBeforeCallAsync(run, ct) is { } stop)
            {
                return run.Result(stop);
            }

            var called = await LabelOneAsync(run, candidate, ct);
            if (run.ConsecutiveFailures >= run.L.ConsecutiveFailureStop)
            {
                return run.Result(LabellingRunResult.ConsecutiveFailures);
            }

            if (called && live && run.L.DelayMs > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(run.L.DelayMs), timeProvider, ct);
            }
        }

        return run.Result(null);
    }

    private async Task<string?> StopBeforeCallAsync(Run run, CancellationToken ct)
    {
        if (timeProvider.GetUtcNow() - run.StartedAt >= TimeSpan.FromMinutes(run.L.MaxRunMinutes))
        {
            return LabellingRunResult.MaxRunMinutes;
        }

        return run.Live && await CallsTodayAsync(run.Source, ct) >= run.L.MaxCallsPerDay ? LabellingRunResult.DailyCap : null;
    }

    // True when the labeller was called.
    private async Task<bool> LabelOneAsync(Run run, Guid videoId, CancellationToken ct)
    {
        var input = await LoadInputAsync(videoId, ct);
        if (input is null)
        {
            return false;
        }

        var label = await RecordCallAsync(run, videoId, ct);
        if (label is null)
        {
            return false;
        }

        var labeller = run.Live ? (IVideoLabeller)llmLabeller : fixtureLabeller;
        var attempt = await labeller.LabelAsync(input, run.Context(label.Calls), ct);
        Apply(run, label, attempt, input.VideoId);
        await SaveAsync(run, input.VideoId, ct);
        return true;
    }

    // The call is counted and saved before it is made. If that save fails, the call is not made. A label already at a
    // limit (a crash or failed save after its last call left no answer applied, or a limit lowered in config) is
    // exhausted, not called.
    private async Task<VideoLabel?> RecordCallAsync(Run run, Guid videoId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var label = await FindLabelAsync(videoId, run.L.LabellerVersion, ct);
        if (label is not null && AtALimit(run, label))
        {
            label.ExhaustedAt = now;
            run.Exhausted++;
            await SaveAsync(run, $"the exhaustion of {videoId}", ct);
            return null;
        }

        if (label is null)
        {
            label = new VideoLabel
            {
                CohortVideoId = videoId, LabellerVersion = run.L.LabellerVersion, PromptHash = run.Hash,
                RequestedModel = run.Live ? run.L.Model : FixtureModel, FirstAttemptAt = now, Source = run.Source,
            };
            db.VideoLabels.Add(label);
        }

        label.Calls++;
        label.LastAttemptAt = now;
        if (run.Live)
        {
            db.LabellingCalls.Add(new LabellingCall
            {
                At = now, QuotaDay = QuotaDay.For(now), CohortVideoId = videoId, LabellerVersion = run.L.LabellerVersion,
                Source = run.Source,
            });
        }

        return await SaveAsync(run, videoId: null, ct) ? label : null;
    }

    private void Apply(Run run, VideoLabel label, LabelAttempt attempt, string videoId)
    {
        var now = timeProvider.GetUtcNow();
        switch (attempt.Kind)
        {
            case LabelAttemptKind.Labelled:
                (label.LabelledAt, label.FormatDefinitionId, label.IsNoneOfThese, label.StoryType, label.LastError) =
                    (now, attempt.FormatId, attempt.IsNoneOfThese, attempt.StoryType, null);
                run.Labelled++;
                run.ConsecutiveFailures = 0;
                return;
            case LabelAttemptKind.Rejected:
                label.Attempts++;
                run.Rejected++;
                run.ConsecutiveFailures = 0;
                break;
            case LabelAttemptKind.CallFailed:
                label.CallFailures++;
                run.CallFailures++;
                run.ConsecutiveFailures++;
                logger.LogWarning("Labelling call failed for {VideoId}: {Code}", videoId, attempt.Code);
                break;
        }

        label.LastError = attempt.Code;
        if (AtALimit(run, label))
        {
            label.ExhaustedAt = now;
            run.Exhausted++;
        }
    }

    private static bool AtALimit(Run run, VideoLabel label) =>
        label.Attempts >= run.L.MaxAttempts || label.Calls >= run.L.MaxCallsPerVideo;

    private async Task<bool> SaveAsync(Run run, string? videoId, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("Labelling could not save for {VideoId}: {ErrorType}", videoId ?? "a call record", ex.GetType().Name);
            db.ChangeTracker.Clear();
            run.SaveFailures++;
            return false;
        }
    }

    private sealed class Run(FormatPredictorLabellingOptions l, DataSource source, bool live, string hash,
        IReadOnlyList<LabelFormat> formats, string system, DateTimeOffset startedAt)
    {
        public FormatPredictorLabellingOptions L { get; } = l;
        public DataSource Source { get; } = source;
        public bool Live { get; } = live;
        public string Hash { get; } = hash;
        public DateTimeOffset StartedAt { get; } = startedAt;
        public int Labelled { get; set; }
        public int Rejected { get; set; }
        public int CallFailures { get; set; }
        public int Exhausted { get; set; }
        public int SaveFailures { get; set; }
        public int ConsecutiveFailures { get; set; }

        public LabelContext Context(int callNumber) => new(formats, system, L.Model, callNumber);

        public int Awaiting { get; set; }

        public LabellingRunResult Result(string? stop) =>
            new(Labelled, Rejected, CallFailures, Exhausted, SaveFailures, stop) { Awaiting = Awaiting };
    }
}
