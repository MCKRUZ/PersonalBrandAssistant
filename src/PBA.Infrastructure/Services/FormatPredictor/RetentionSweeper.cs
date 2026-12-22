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
        await DeleteVanishedParentSnapshotsAsync(tally, ct);
        await DeleteExpiredStatisticsAsync(tally, approvedLimits, limits, now, ct);
        await DeleteStaleMetadataAsync(tally, limits, now, ct);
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

    // Runs in guard mode: a vanished channel's statistics go at once, approved or not.
    private Task DeleteVanishedParentSnapshotsAsync(RetentionTally tally, CancellationToken ct) =>
        DeleteAsync<CohortChannelSnapshot>(tally, c => db.CohortChannelSnapshots
            .Where(s => db.CohortChannels.Any(p => p.Id == s.CohortChannelId && p.Status == CohortStatus.Vanished))
            .ExecuteDeleteAsync(c), ct);

    // Approved statistics also need their channel re-confirmed within ConfirmationDays; a null
    // LastConfirmedAt counts as unconfirmed, because the evaluator always sets it with the snapshot.
    private Task DeleteExpiredStatisticsAsync(
        RetentionTally tally, bool approved, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Statistics, approved, limits, now);
        var confirmedAfter = RetentionPolicy.ConfirmationCutoff(limits, now);
        var expired = approved
            ? db.CohortChannelSnapshots.Where(s => s.CapturedAt < cutoff
                || db.CohortChannels.Any(p => p.Id == s.CohortChannelId
                    && (p.LastConfirmedAt == null || p.LastConfirmedAt < confirmedAfter)))
            : db.CohortChannelSnapshots.Where(s => s.CapturedAt < cutoff);
        return DeleteAsync<CohortChannelSnapshot>(tally, c => expired.ExecuteDeleteAsync(c), ct);
    }

    // Runs in guard mode: approval never lengthens the metadata clock.
    private Task DeleteStaleMetadataAsync(RetentionTally tally, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Metadata, approved: false, limits, now);
        return DeleteAsync<CohortChannelMetadata>(tally, c => db.CohortChannelMetadata
            .Where(m => m.RefreshedAt < cutoff).ExecuteDeleteAsync(c), ct);
    }

    // Children before key rows; the database cascades any remaining children, which are not counted.
    private async Task DeleteExpiredDerivedAsync(
        RetentionTally tally, bool approved, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Derived, approved, limits, now);
        await DeleteAsync<DiscoveryHit>(tally, c => db.DiscoveryHits.Where(h => h.FoundAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<DiscoveryRun>(tally, c => db.DiscoveryRuns.Where(r => r.RanAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<EnrolmentDecision>(tally, c => db.EnrolmentDecisions.Where(d => d.DecidedAt < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<CohortChannel>(tally, c => db.CohortChannels.Where(ch => ch.FirstFoundAt < cutoff).ExecuteDeleteAsync(c), ct);
    }

    // FormatDefinitions are kept indefinitely. The run being written is young, so it is never caught.
    private async Task DeleteExpiredOwnAsync(RetentionTally tally, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = RetentionPolicy.CutoffFor(RetentionClass.Own, approved: false, limits, now);
        await DeleteAsync<QuotaLedgerEntry>(tally, c => db.QuotaLedgerEntries.Where(e => e.At < cutoff).ExecuteDeleteAsync(c), ct);
        await DeleteAsync<RetentionRun>(tally, c => db.RetentionRuns.Where(r => r.StartedAt < cutoff).ExecuteDeleteAsync(c), ct);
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
