using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Retention;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>
/// Read-only report on the Format Predictor for the owner's review: gates, today's quota, retention, whether the
/// collector would run, per-stratum sample counts, the tracking block (TrackingStatusReader), the settings slice 6 switches and
/// the live-week block (LiveWeekStatusReader) for the active source. Calls no data source, reserves no
/// quota and writes nothing. Quota is read from the ledger by the same rules as QuotaGuard, never from the guard.
/// </summary>
public static class GetFormatPredictorStatus
{
    public const string CountsLabel =
        "PBA's own counts, from its own sample and its own quota ledger. Not YouTube figures.";

    public const string DisabledBlock = "Disabled: FormatPredictor:Enabled is false";

    public const string SkippedDeletesWarning =
        "The last retention run skipped approval-dependent deletes because approval was withdrawn after an approved run. " +
        "Data is kept at the approved limits until you set FormatPredictor:ConfirmApprovalRevoked to true.";

    public record Query : IRequest<Result<FormatPredictorStatusDto>>;

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader,
        IRetentionHealth retentionHealth) : IRequestHandler<Query, Result<FormatPredictorStatusDto>>
    {
        public async Task<Result<FormatPredictorStatusDto>> Handle(Query request, CancellationToken ct)
        {
            var s = settingsReader.Read();
            var source = (DataSource)s.Source;
            var verdict = await retentionHealth.CheckAsync(ct);
            var quota = await ReadQuotaAsync(s, source, ct);
            var strata = await ReadStrataAsync(s.StratumTarget, source, ct);
            var tracking = await TrackingStatusReader.ReadAsync(db, s, source, ct);
            var labels = await LabellingStatusReader.ReadAsync(db, s, source, ct);
            var liveWeek = await LiveWeekStatusReader.ReadAsync(db, s, source, ct);
            var retention = Retention(verdict);
            var blockedBy = BlockedBy(s.Enabled, verdict);

            var warnings = new List<string>();
            if (!verdict.IsHealthy && verdict.Reason is not null)
            {
                warnings.Add($"Retention unhealthy: {verdict.Reason}");
            }

            if (retention.ApprovalDependentDeletesSkipped)
            {
                warnings.Add(SkippedDeletesWarning);
            }

            if (labels.PromptDrift)
            {
                warnings.Add(LabellingStatusReader.PromptDriftWarning);
            }

            return Result<FormatPredictorStatusDto>.Success(new FormatPredictorStatusDto(
                CountsLabel,
                new FlagsDto(s.Enabled, s.DerivedMetricsApproved, s.HasApprovalReference, s.ConfirmApprovalRevoked, s.Source),
                quota, retention, new CollectorHealthDto(blockedBy.Count == 0, blockedBy), strata, tracking, labels,
                Settings(s), liveWeek, warnings));
        }

        private static CollectorSettingsDto Settings(FormatPredictorSettingsView s) => new(
            s.Source, s.Enabled, s.DerivedMetricsApproved, s.SharedDailyUnits, s.SearchDailyCalls, s.BatchGetStatsDailyCalls,
            s.Labelling.Enabled, s.Labelling.MaxCallsPerDay, s.Tracking.VanishAfterMisses, s.Tracking.MinHoursBetweenMisses);

        private async Task<QuotaStatusDto> ReadQuotaAsync(FormatPredictorSettingsView s, DataSource source, CancellationToken ct)
        {
            var today = db.QuotaLedgerEntries.AsNoTracking().Where(e => e.QuotaDay == s.CurrentQuotaDay && e.Source == source);
            var used = await today
                .GroupBy(e => e.Bucket)
                .Select(g => new { Bucket = g.Key, Units = g.Sum(e => e.Units) })
                .ToDictionaryAsync(x => x.Bucket, x => x.Units, ct);
            var closed = await today
                .Where(e => e.Outcome == QuotaCallOutcome.QuotaExceeded)
                .Select(e => e.Bucket)
                .Distinct()
                .ToListAsync(ct);

            var buckets = Enum.GetValues<QuotaBucket>().Select(bucket =>
            {
                var units = used.GetValueOrDefault(bucket);
                var ceiling = Ceiling(s, bucket);
                return new QuotaBucketStatusDto(bucket, units, ceiling, Math.Max(0, ceiling - units), closed.Contains(bucket));
            });
            return new QuotaStatusDto(s.CurrentQuotaDay, [.. buckets]);
        }

        private static int Ceiling(FormatPredictorSettingsView s, QuotaBucket bucket) => bucket switch
        {
            QuotaBucket.Shared => s.SharedDailyUnits,
            QuotaBucket.Search => s.SearchDailyCalls,
            QuotaBucket.BatchGetStats => s.BatchGetStatsDailyCalls,
            _ => throw new ArgumentOutOfRangeException(nameof(bucket), bucket, "Unknown quota bucket."),
        };

        private async Task<IReadOnlyList<StratumCountsDto>> ReadStrataAsync(int target, DataSource source, CancellationToken ct)
        {
            var channels = await db.CohortChannels.AsNoTracking()
                .Where(c => c.Source == source)
                .Select(c => new ChannelRow(c.Id, c.StratumFormatId, c.Status, c.EnrolledAt))
                .ToListAsync(ct);
            var rejectedIds = channels.Where(c => c.Status == CohortStatus.Rejected).Select(c => c.Id).ToList();
            var latest = (await db.EnrolmentDecisions.AsNoTracking()
                    .Where(d => rejectedIds.Contains(d.CohortChannelId))
                    .ToListAsync(ct))
                .GroupBy(d => d.CohortChannelId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id).First());

            var withChannels = channels.Select(c => c.StratumFormatId).Distinct().ToList();
            var formats = await db.FormatDefinitions.AsNoTracking()
                .Where(f => f.IsActive || withChannels.Contains(f.Id))
                .ToListAsync(ct);

            return [.. formats.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f =>
            {
                var mine = channels.Where(c => c.StratumFormatId == f.Id).ToList();
                var buckets = mine.Where(c => c.Status == CohortStatus.Rejected)
                    .Select(c => RejectionClassifier.Classify(latest.GetValueOrDefault(c.Id)))
                    .ToList();
                return new StratumCountsDto(f.Id, f.Key, f.Name, f.IsActive, target,
                    Count(mine, CohortStatus.Candidate), mine.Count(r => r.EnrolledAt != null), mine.Count(r => r.Status == CohortStatus.Vanished && r.EnrolledAt == null),
                    mine.Count(r => r.Status == CohortStatus.Vanished && r.EnrolledAt != null),
                    buckets.Count, ByRule(buckets));
            })];

            static int Count(IEnumerable<ChannelRow> rows, CohortStatus status) => rows.Count(r => r.Status == status);
        }

        private static RejectedByRuleDto ByRule(IReadOnlyList<RejectionBucket> buckets)
        {
            int Of(RejectionBucket bucket) => buckets.Count(b => b == bucket);
            return new RejectedByRuleDto(
                Of(RejectionBucket.OverSubscriberCap), Of(RejectionBucket.SubscribersHidden),
                Of(RejectionBucket.AgeUndeterminable), Of(RejectionBucket.StratumFull), Of(RejectionBucket.TooOld),
                Of(RejectionBucket.EvaluationError),
                Of(RejectionBucket.Unclassified));
        }

        private static IReadOnlyList<string> BlockedBy(bool enabled, RetentionHealthVerdict verdict)
        {
            var blocked = new List<string>();
            if (!enabled)
            {
                blocked.Add(DisabledBlock);
            }

            if (!verdict.IsHealthy)
            {
                blocked.Add($"{PublicChannelErrorCodes.RetentionUnhealthy}: {verdict.Reason}");
            }

            return blocked;
        }

        private static RetentionStatusDto Retention(RetentionHealthVerdict verdict)
        {
            var run = verdict.LastCompletedRun;
            return new RetentionStatusDto(verdict.IsHealthy, verdict.Reason,
                run?.StartedAt, run?.CompletedAt, run?.ApprovedAtRun,
                run?.ApprovalDependentDeletesSkipped ?? false,
                run is null ? [] : [.. run.FailedTables],
                run is null ? new Dictionary<string, int>() : new Dictionary<string, int>(run.DeletedByTable));
        }

        private sealed record ChannelRow(Guid Id, Guid StratumFormatId, CohortStatus Status, DateTimeOffset? EnrolledAt);
    }
}
