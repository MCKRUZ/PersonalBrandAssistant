using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Enrols, defers or rejects due channels in first-found order. Each channel's writes are saved once, at the
/// end; a failing channel is cleared from the change tracker and recorded as a failed attempt, so it can't
/// stall the run or corrupt other rows. Quota, rate and approval refusals end the run without counting an
/// attempt. Nothing it touches carries a view count.
/// </summary>
public sealed class EnrolmentEvaluator(
    ApplicationDbContext db,
    IPublicChannelDataSource dataSource,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider,
    ILogger<EnrolmentEvaluator> logger) : ICollectorStep
{
    public const int ChannelsPerCall = 50;

    public string Name => "Enrolment";

    Task ICollectorStep.RunAsync(CancellationToken ct) => RunAsync(ct);

    public async Task<EnrolmentRunResult> RunAsync(CancellationToken ct)
    {
        var run = new RunState(timeProvider.GetUtcNow(), options.CurrentValue.Enrolment, dataSource.Source);
        // Was enrolled: a later vanish must not free the slot (selection by outcome).
        run.StratumCounts = await db.CohortChannels.AsNoTracking()
            .Where(c => c.EnrolledAt != null && c.Source == run.Source)
            .GroupBy(c => c.StratumFormatId)
            .Select(g => new { FormatId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.FormatId, g => g.Count, ct);

        // Loaded once: a channel that fails stays due, and must not be picked up again within this run.
        string? stop = null;
        foreach (var batch in (await LoadDueAsync(run, ct)).Chunk(ChannelsPerCall))
        {
            stop = await RunBatchAsync(run, batch, ct);
            if (stop is not null)
            {
                break;
            }
        }

        var result = run.Result(stop);
        logger.LogInformation("Enrolment run: {Enrolled} enrolled, {Rejected} rejected, {Deferred} deferred, {Vanished} vanished, "
            + "{Failed} failed attempts; stopped by {StopCode}", result.Enrolled, result.Rejected, result.Deferred,
            result.Vanished, result.FailedAttempts, result.StopCode ?? "nothing");
        return result;
    }

    private async Task<IReadOnlyList<DueChannel>> LoadDueAsync(RunState run, CancellationToken ct)
    {
        var due = await db.CohortChannels.AsNoTracking()
            .Where(c => c.Source == run.Source && (c.Status == CohortStatus.Candidate
                || (c.Status == CohortStatus.Deferred && c.NextEvaluationAt <= run.Now)))
            .Select(c => new DueChannel(c.Id, c.ChannelId, c.FirstFoundAt))
            .ToListAsync(ct);
        return [.. due.OrderBy(d => d.FirstFoundAt).ThenBy(d => d.ChannelId, StringComparer.Ordinal)];
    }

    private async Task<string?> RunBatchAsync(RunState run, DueChannel[] batch, CancellationToken ct)
    {
        Result<IReadOnlyList<ChannelFacts>> result;
        try
        {
            result = await dataSource.GetChannelsAsync([.. batch.Select(d => d.ChannelId)], ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Enrolment could not read a batch of {Count} channels", batch.Length);
            result = PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(PublicChannelErrorCodes.Upstream);
        }

        if (!result.IsSuccess)
        {
            var code = PublicChannelErrorCodes.CodeOf(result);
            if (IsStop(code))
            {
                return code;
            }

            // Retrying the same batch every run would stall the queue, so every channel in it counts an attempt.
            logger.LogWarning("Enrolment batch failed with {Code}; recording a failed attempt for each channel", code);
            foreach (var due in batch)
            {
                await RecordFailedAttemptAsync(run, due, ct);
            }

            return null;
        }

        var facts = result.Value!.ToDictionary(f => f.ChannelId, StringComparer.Ordinal);
        foreach (var due in batch)
        {
            var stop = facts.TryGetValue(due.ChannelId, out var found)
                ? await EvaluateChannelAsync(run, due, found, ct)
                : await MarkVanishedAsync(run, due, ct);
            if (stop is not null)
            {
                return stop;
            }
        }

        return null;
    }

    private async Task<string?> EvaluateChannelAsync(RunState run, DueChannel due, ChannelFacts found, CancellationToken ct)
    {
        try
        {
            var channel = await db.CohortChannels.SingleAsync(c => c.Id == due.Id, ct);
            channel.EvaluationCount++;
            var facts = new EnrolmentFacts(found.AccountCreatedAt, found.Subscribers, found.VideoCount, null, null, false,
                channel.Status == CohortStatus.Candidate, run.StratumCounts.GetValueOrDefault(channel.StratumFormatId),
                channel.FirstFoundAt);
            await UpsertMetadataAsync(run, channel.Id, found, ct);
            await AddSnapshotAsync(run, channel.Id, found, ct);
            channel.LastConfirmedAt = run.Now;

            var verdict = EnrolmentRules.Evaluate(facts, run.Thresholds, run.Now);
            if (verdict.NeedsUploadHistory)
            {
                var history = await ReadHistoryAsync(run, found.UploadsPlaylistId, ct);
                if (history.StopCode is not null)
                {
                    db.ChangeTracker.Clear();
                    return history.StopCode;
                }

                verdict = EnrolmentRules.Evaluate(facts with
                {
                    FirstUploadAt = history.FirstUploadAt, PublicUploadsSeen = history.Count, UploadHistoryComplete = history.Complete,
                }, run.Thresholds, run.Now);
            }

            var outcome = ApplyVerdict(run, channel, verdict);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            run.Count(outcome, channel.StratumFormatId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Enrolment failed for channel {ChannelId}; recording a failed attempt", due.ChannelId);
            db.ChangeTracker.Clear();
            await RecordFailedAttemptAsync(run, due, ct);
        }

        return null;
    }

    // Every column comes from the same channels.list result, so RefreshedAt may be set.
    private async Task UpsertMetadataAsync(RunState run, Guid channelId, ChannelFacts found, CancellationToken ct)
    {
        var metadata = await db.CohortChannelMetadata.FindAsync([channelId], ct);
        if (metadata is null)
        {
            metadata = new CohortChannelMetadata { CohortChannelId = channelId, UploadsPlaylistId = found.UploadsPlaylistId };
            db.CohortChannelMetadata.Add(metadata);
        }

        metadata.AccountCreatedAt = found.AccountCreatedAt;
        metadata.UploadsPlaylistId = found.UploadsPlaylistId;
        metadata.RefreshedAt = run.Now;
        metadata.Source = run.Source;
    }

    // One snapshot per channel per quota day: the first capture of the day stands.
    private async Task AddSnapshotAsync(RunState run, Guid channelId, ChannelFacts found, CancellationToken ct)
    {
        var day = QuotaDay.For(run.Now);
        if (await db.CohortChannelSnapshots.AnyAsync(s => s.CohortChannelId == channelId && s.CapturedOn == day, ct))
        {
            return;
        }

        db.CohortChannelSnapshots.Add(new CohortChannelSnapshot
        {
            CohortChannelId = channelId, CapturedOn = day, Subscribers = found.Subscribers, VideoCount = found.VideoCount,
            CapturedAt = run.Now, Source = run.Source,
        });
    }

    private async Task<UploadHistory> ReadHistoryAsync(RunState run, string playlistId, CancellationToken ct)
    {
        string? token = null;
        DateTimeOffset? first = null;
        long count = 0;
        var pages = 0;
        do
        {
            var page = await dataSource.GetUploadsPageAsync(playlistId, token, ct);
            if (!page.IsSuccess)
            {
                var code = PublicChannelErrorCodes.CodeOf(page);
                return IsStop(code)
                    ? new UploadHistory(null, 0, false, code)
                    : throw new UploadHistoryUnavailableException(code);
            }

            foreach (var item in page.Value!.Items)
            {
                count++;
                first = first is null || item.VideoPublishedAt < first ? item.VideoPublishedAt : first;
            }

            token = page.Value.NextPageToken;
            pages++;
        }
        while (token is not null && pages < run.Settings.MaxUploadPages);

        return new UploadHistory(first, count, token is null, null);
    }

    private EnrolmentOutcome ApplyVerdict(RunState run, CohortChannel channel, EnrolmentVerdict verdict)
    {
        var outcome = verdict.Outcome ?? throw new InvalidOperationException("A provisional verdict can't be persisted.");
        db.EnrolmentDecisions.Add(Decision(run, channel.Id, outcome, verdict.Reasons));
        channel.ReusedAccount = verdict.ReusedAccount;
        channel.Status = outcome switch
        {
            EnrolmentOutcome.Enrolled => CohortStatus.Enrolled,
            EnrolmentOutcome.Deferred => CohortStatus.Deferred,
            _ => CohortStatus.Rejected,
        };
        channel.NextEvaluationAt = outcome == EnrolmentOutcome.Deferred
            ? run.Now.AddDays(run.Settings.DeferredRecheckDays)
            : null;
        if (outcome == EnrolmentOutcome.Enrolled)
        {
            channel.EnrolledAt = run.Now;
            channel.AgeAtEnrolmentDays = verdict.AgeDays;
        }

        return outcome;
    }

    // channels.list is the only authority on vanishing. No metadata or snapshot, and LastConfirmedAt stays.
    private async Task<string?> MarkVanishedAsync(RunState run, DueChannel due, CancellationToken ct)
    {
        try
        {
            var channel = await db.CohortChannels.SingleAsync(c => c.Id == due.Id, ct);
            channel.EvaluationCount++;
            channel.Status = CohortStatus.Vanished;
            channel.NextEvaluationAt = null;
            db.EnrolmentDecisions.Add(Decision(run, channel.Id, EnrolmentOutcome.Vanished, EnrolmentRules.AllNotEvaluated()));
            await db.SaveChangesAsync(ct);
            run.Count(EnrolmentOutcome.Vanished, channel.StratumFormatId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Enrolment could not mark channel {ChannelId} vanished; recording a failed attempt", due.ChannelId);
            db.ChangeTracker.Clear();
            await RecordFailedAttemptAsync(run, due, ct);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        return null;
    }

    // Failed attempts = attempts minus decisions, because every successful attempt writes exactly one decision.
    // A lost save here errs toward retrying, never toward a wrong rejection.
    private async Task RecordFailedAttemptAsync(RunState run, DueChannel due, CancellationToken ct)
    {
        try
        {
            var channel = await db.CohortChannels.SingleAsync(c => c.Id == due.Id, ct);
            channel.EvaluationCount++;
            var decisions = await db.EnrolmentDecisions.CountAsync(d => d.CohortChannelId == due.Id, ct);
            var errored = channel.EvaluationCount - decisions >= run.Settings.MaxEvaluationAttempts;
            if (errored)
            {
                channel.Status = CohortStatus.Rejected;
                channel.NextEvaluationAt = null;
                db.EnrolmentDecisions.Add(Decision(run, channel.Id, EnrolmentOutcome.Rejected, EnrolmentRules.AllNotEvaluated()));
            }

            await db.SaveChangesAsync(ct);
            run.FailedAttempts++;
            if (errored)
            {
                run.Count(EnrolmentOutcome.Rejected, channel.StratumFormatId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Enrolment could not record a failed attempt for channel {ChannelId}", due.ChannelId);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private static EnrolmentDecision Decision(RunState run, Guid channelId, EnrolmentOutcome outcome,
        IReadOnlyList<EnrolmentReasonResult> reasons) => new()
    {
        CohortChannelId = channelId, DecidedAt = run.Now, Outcome = outcome, Reasons = reasons,
        RulesVersion = run.Settings.RulesVersion, Source = run.Source,
    };

    // Stops are not attempts: a refusal says nothing about the channel in hand.
    private static bool IsStop(string? code) => code is PublicChannelErrorCodes.QuotaRefused
        or PublicChannelErrorCodes.QuotaExceeded or PublicChannelErrorCodes.RateLimited or PublicChannelErrorCodes.NotApproved;

    private sealed record DueChannel(Guid Id, string ChannelId, DateTimeOffset FirstFoundAt);

    private sealed record UploadHistory(DateTimeOffset? FirstUploadAt, long Count, bool Complete, string? StopCode);

    private sealed class UploadHistoryUnavailableException(string? code)
        : Exception($"Upload history could not be read: {code ?? "unknown error"}");

    /// <summary>Per-run state: one clock reading for every decision, the stratum counts, and the tallies.</summary>
    private sealed class RunState(DateTimeOffset now, FormatPredictorEnrolmentOptions settings, DataSource source)
    {
        public DateTimeOffset Now { get; } = now;
        public FormatPredictorEnrolmentOptions Settings { get; } = settings;
        public DataSource Source { get; } = source;
        public EnrolmentThresholds Thresholds { get; } = new(settings.SubscriberCapAtFirstSight, settings.MaxAgeDays,
            settings.MinimumUploads, settings.MaxUploadPages, settings.StratumTarget, settings.ReusedAccountGapDays);
        public Dictionary<Guid, int> StratumCounts { get; set; } = [];
        public int FailedAttempts { get; set; }
        private readonly Dictionary<EnrolmentOutcome, int> _counts = [];

        // The stratum count grows only after an enrolment's save succeeds.
        public void Count(EnrolmentOutcome outcome, Guid stratumId)
        {
            _counts[outcome] = _counts.GetValueOrDefault(outcome) + 1;
            if (outcome == EnrolmentOutcome.Enrolled)
            {
                StratumCounts[stratumId] = StratumCounts.GetValueOrDefault(stratumId) + 1;
            }
        }

        public EnrolmentRunResult Result(string? stopCode) => new(
            _counts.GetValueOrDefault(EnrolmentOutcome.Enrolled), _counts.GetValueOrDefault(EnrolmentOutcome.Rejected),
            _counts.GetValueOrDefault(EnrolmentOutcome.Deferred), _counts.GetValueOrDefault(EnrolmentOutcome.Vanished),
            FailedAttempts, stopCode);
    }
}
