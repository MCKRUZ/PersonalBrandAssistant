using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Features.FormatPredictor.Retention;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Deletes expired Format Predictor rows, whole rows only, one statement per table and no wrapping
/// transaction. A failing table is logged, recorded in FailedTables, and the pass continues. Every predicate
/// is a strict "older than the cutoff" and none mentions Source: fixture rows expire exactly like live rows.
/// A vanished video's raw rows, and a vanished channel's videos' raw rows, go at the next run whatever the
/// approval state.
/// <para>Downgrade guard: if the last completed run saw approval or skipped for it, and the config is now
/// unapproved without FormatPredictor:ConfirmApprovalRevoked, the approval-dependent deletes run at the
/// approved limits instead of the 30-day ones, so a dropped config value cannot mass-delete history. They
/// still run: the 36-month cap and the re-confirmation rule keep applying. The guard carries forward until
/// confirmed, recorded as ApprovalDependentDeletesSkipped.</para>
/// </summary>
public sealed class RetentionSweeper(
    ApplicationDbContext db,
    IOptionsMonitor<FormatPredictorOptions> optionsMonitor,
    TimeProvider timeProvider,
    ILogger<RetentionSweeper> logger)
{
    /// <summary>One full pass. CompletedAt is written last.</summary>
    public async Task<RetentionRun> SweepAsync(CancellationToken ct)
    {
        var options = optionsMonitor.CurrentValue;
        var now = timeProvider.GetUtcNow();
        var limits = ToLimits(options.Retention);
        var approved = options.DerivedMetricsApproved;
        var guardActive = await IsGuardActiveAsync(approved, options.ConfirmApprovalRevoked, ct);
        if (guardActive)
        {
            logger.LogError("Retention is holding approval-dependent rows at the approved limits: an earlier run saw approval "
                + "and the config is now unapproved. Set FormatPredictor:ConfirmApprovalRevoked=true once revocation is confirmed.");
        }

        // Saved at once, so a crash mid-pass leaves visible evidence of an incomplete run.
        var run = new RetentionRun { StartedAt = now, ApprovedAtRun = approved };
        db.RetentionRuns.Add(run);
        await db.SaveChangesAsync(ct);

        var approvedLimits = approved || guardActive;
        var tally = new RetentionTally();
        await DeleteVanishedRawAsync(tally, ct);
        await DeleteExpiredStatisticsAsync(tally, approvedLimits, limits, now, ct);
        await DeleteStaleMetadataAsync(tally, limits, now, ct);
        await DeleteStaleTextAsync(tally, limits, now, ct);
        await DeleteExpiredDerivedAsync(tally, approvedLimits, limits, now, ct);

        await DeleteExpiredOwnAsync(tally, limits, now, ct);

        run.ApprovalDependentDeletesSkipped = guardActive;
        run.DeletedByTable = tally.Deleted;
        run.FailedTables = tally.Failed;
        run.CompletedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return run;
    }

    private async Task<bool> IsGuardActiveAsync(bool approved, bool revocationConfirmed, CancellationToken ct)
    {
        if (approved || revocationConfirmed)
        {
            return false;
        }

        var last = await db.RetentionRuns.AsNoTracking()
            .Where(r => r.CompletedAt != null)
            .OrderByDescending(r => r.CompletedAt)
            .FirstOrDefaultAsync(ct);
        return last is not null && (last.ApprovedAtRun || last.ApprovalDependentDeletesSkipped);
    }

    // Videos that are vanished, or whose channel is. Used inside other lambdas, where EF inlines it as IN (subquery).
    private IQueryable<Guid> VanishedVideoIds() => db.CohortVideos
        .Where(v => v.Status == VideoTrackingStatus.Vanished
            || db.CohortChannels.Any(p => p.Id == v.CohortChannelId && p.Status == CohortStatus.Vanished))
        .Select(v => v.Id);

    // Runs in guard mode and in both approval states: raw data of something gone from public view goes at once.
    // Key rows, outcomes and tracking rows are Derived and stay.
    private async Task DeleteVanishedRawAsync(RetentionTally tally, CancellationToken ct)
    {
        await DeleteAsync<CohortChannelSnapshot>(tally, c => db.CohortChannelSnapshots
            .Where(s => db.CohortChannels.Any(p => p.Id == s.CohortChannelId && p.Status == CohortStatus.Vanished))
            .ExecuteDeleteAsync(c), ct);
        var vanished = VanishedVideoIds();
        await DeleteAsync<CohortVideoSnapshot>(tally, c => db.CohortVideoSnapshots
            .Where(s => vanished.Contains(s.CohortVideoId)).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortVideoMetadata>(tally, c => db.CohortVideoMetadata
            .Where(m => vanished.Contains(m.CohortVideoId)).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortVideoFlags>(tally, c => db.CohortVideoFlags
            .Where(f => vanished.Contains(f.CohortVideoId)).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortVideoText>(tally, c => db.CohortVideoText
            .Where(t => vanished.Contains(t.CohortVideoId)).ExecuteDeleteAsync(c), ct);
    }

    // Approved statistics also need their own parent (the channel for channel snapshots, the video for video
    // snapshots) re-confirmed within ConfirmationDays. A null LastConfirmedAt counts as unconfirmed, because
    // every save that writes a snapshot also sets its parent's LastConfirmedAt.
    private async Task DeleteExpiredStatisticsAsync(
        RetentionTally tally, bool approved, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Statistics, approved, limits, now);
        var confirmedAfter = RetentionPolicy.ConfirmationCutoff(limits, now);
        var expiredChannel = approved
            ? db.CohortChannelSnapshots.Where(s => s.CapturedAt < cutoff
                || db.CohortChannels.Any(p => p.Id == s.CohortChannelId
                    && (p.LastConfirmedAt == null || p.LastConfirmedAt < confirmedAfter)))
            : db.CohortChannelSnapshots.Where(s => s.CapturedAt < cutoff);
        await DeleteAsync<CohortChannelSnapshot>(tally, c => expiredChannel.ExecuteDeleteAsync(c), ct);

        var expiredVideo = approved
            ? db.CohortVideoSnapshots.Where(s => s.CapturedAt < cutoff
                || db.CohortVideos.Any(v => v.Id == s.CohortVideoId
                    && (v.LastConfirmedAt == null || v.LastConfirmedAt < confirmedAfter)))
            : db.CohortVideoSnapshots.Where(s => s.CapturedAt < cutoff);
        await DeleteAsync<CohortVideoSnapshot>(tally, c => expiredVideo.ExecuteDeleteAsync(c), ct);
    }

    // Runs in guard mode: approval never lengthens the metadata clock.
    private async Task DeleteStaleMetadataAsync(RetentionTally tally, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Metadata, approved: false, limits, now);
        await DeleteAsync<CohortChannelMetadata>(tally, c => db.CohortChannelMetadata
            .Where(m => m.RefreshedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortVideoMetadata>(tally, c => db.CohortVideoMetadata
            .Where(m => m.RefreshedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortVideoFlags>(tally, c => db.CohortVideoFlags
            .Where(f => f.RefreshedAt < cutoff).ExecuteDeleteAsync(c), ct);
    }

    // Runs in guard mode: approval never lengthens the text clock.
    private Task DeleteStaleTextAsync(RetentionTally tally, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Text, approved: false, limits, now);
        return DeleteAsync<CohortVideoText>(tally, c => db.CohortVideoText
            .Where(t => t.RefreshedAt < cutoff).ExecuteDeleteAsync(c), ct);
    }

    // Children before key rows; the database cascades any remaining children, which are not counted.
    private async Task DeleteExpiredDerivedAsync(
        RetentionTally tally, bool approved, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Derived, approved, limits, now);
        await DeleteAsync<DiscoveryHit>(tally, c => db.DiscoveryHits.Where(h => h.FoundAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<DiscoveryRun>(tally, c => db.DiscoveryRuns.Where(r => r.RanAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<EnrolmentDecision>(tally, c => db.EnrolmentDecisions.Where(d => d.DecidedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<LabelCheckItem>(tally, c => db.LabelCheckItems.Where(i => i.CreatedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<LabelCheckSample>(tally, c => db.LabelCheckSamples.Where(s => s.CreatedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<VideoLabel>(tally, c => db.VideoLabels.Where(l => l.FirstAttemptAt < cutoff).ExecuteDeleteAsync(c), ct);
        // Slice 7's rows, children before parents; each also cascades with its channel or freeze.
        await DeleteAsync<FormatVerdictChannel>(tally, c => db.FormatVerdictChannels.Where(v => v.ScoredAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<FormatPrediction>(tally, c => db.FormatPredictions.Where(p => p.PredictedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<FormatModelVerdict>(tally, c => db.FormatModelVerdicts.Where(v => v.ScoredAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<FormatModelVersion>(tally, c => db.FormatModelVersions.Where(v => v.CreatedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<FormatModelFreeze>(tally, c => db.FormatModelFreezes.Where(f => f.FrozenAt < cutoff).ExecuteDeleteAsync(c), ct);
        // Slice 8's owner rows, scores before predictions; both also cascade with the owner's channel.
        await DeleteAsync<OwnerPredictionScore>(tally, c => db.OwnerPredictionScores.Where(s => s.ScoredAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<OwnerPrediction>(tally, c => db.OwnerPredictions.Where(p => p.PredictedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<ModelFeatureSnapshot>(tally, c => db.ModelFeatureSnapshots.Where(s => s.WrittenAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortVideoOutcome>(tally, c => db.CohortVideoOutcomes.Where(o => o.SettledAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortVideo>(tally, c => db.CohortVideos.Where(v => v.FirstSeenAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortChannelTracking>(tally, c => db.CohortChannelTracking
            .Where(t => t.StartedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortChannel>(tally, c => db.CohortChannels.Where(ch => ch.FirstFoundAt < cutoff).ExecuteDeleteAsync(c), ct);
    }

    // FormatDefinitions and LabellerVersionRecords are kept indefinitely. The run being written is young, so it
    // is never caught.
    private async Task DeleteExpiredOwnAsync(RetentionTally tally, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Own, approved: false, limits, now);
        await DeleteAsync<QuotaLedgerEntry>(tally, c => db.QuotaLedgerEntries.Where(e => e.At < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<RetentionRun>(tally, c => db.RetentionRuns.Where(r => r.StartedAt < cutoff).ExecuteDeleteAsync(c), ct);
        // Step endings first, on their own clock, so no pass is deleted from under them.
        await DeleteAsync<CollectorStepRun>(tally, c => db.CollectorStepRuns.Where(s => s.EndedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CollectorPassRun>(tally, c => db.CollectorPassRuns
            .Where(p => p.StartedAt < cutoff && !db.CollectorStepRuns.Any(s => s.CollectorPassRunId == p.Id)).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CollectorRetentionRefusal>(tally, c => db.CollectorRetentionRefusals
            .Where(r => r.LastAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<LabellingCall>(tally, c => db.LabellingCalls.Where(l => l.At < cutoff).ExecuteDeleteAsync(c), ct);
    }

    private async Task DeleteAsync<TEntity>(RetentionTally tally, Func<CancellationToken, Task<int>> delete, CancellationToken ct)
        where TEntity : class
    {
        var table = db.Model.FindEntityType(typeof(TEntity))!.GetTableName()!;
        try
        {
            tally.Add(table, await delete(ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Retention could not delete expired rows from {Table}", table);
            tally.Fail(table);
        }
    }

    private static RetentionLimits ToLimits(FormatPredictorRetentionOptions r) => new(
        r.SafetyMarginDays, r.UnapprovedDays, r.MetadataDays, r.TextDays, r.ConfirmationDays, r.ApprovedMonths, r.OwnTableDays);
}
