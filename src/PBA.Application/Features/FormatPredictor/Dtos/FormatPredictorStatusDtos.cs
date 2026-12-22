using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Dtos;

public sealed record FormatPredictorStatusDto(
    string CountsLabel, FlagsDto Flags, QuotaStatusDto Quota, RetentionStatusDto Retention,
    CollectorHealthDto Collector, IReadOnlyList<StratumCountsDto> Strata, IReadOnlyList<string> Warnings);

public sealed record FlagsDto(bool Enabled, bool DerivedMetricsApproved, bool ApprovalReferenceSet,
    bool ConfirmApprovalRevoked, FormatPredictorSource ActiveSource);

public sealed record QuotaStatusDto(DateOnly QuotaDay, IReadOnlyList<QuotaBucketStatusDto> Buckets);

public sealed record QuotaBucketStatusDto(QuotaBucket Bucket, int Used, int Ceiling, int Remaining, bool ClosedForDay);

public sealed record RetentionStatusDto(bool IsHealthy, string? Reason,
    DateTimeOffset? LastRunStartedAt, DateTimeOffset? LastRunCompletedAt, bool? ApprovedAtRun,
    bool ApprovalDependentDeletesSkipped, IReadOnlyList<string> FailedTables,
    IReadOnlyDictionary<string, int> DeletedByTable);

public sealed record CollectorHealthDto(bool WouldRunNow, IReadOnlyList<string> BlockedBy);

public sealed record StratumCountsDto(Guid FormatId, string FormatKey, string FormatName, bool IsActive, int Target,
    int Candidates, int Deferred, int Enrolled, int Vanished, int RejectedTotal, RejectedByRuleDto RejectedByRule);

public sealed record RejectedByRuleDto(int OverSubscriberCap, int SubscribersHidden, int AgeUndeterminable,
    int StratumFull, int TooOld, int NeverReachedMinimumUploads, int EvaluationError, int Unclassified);
