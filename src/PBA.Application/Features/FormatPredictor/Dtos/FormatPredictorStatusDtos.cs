using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Dtos;

public sealed record FormatPredictorStatusDto(
    string CountsLabel, FlagsDto Flags, QuotaStatusDto Quota, RetentionStatusDto Retention,
    CollectorHealthDto Collector, IReadOnlyList<StratumCountsDto> Strata, TrackingStatusDto Tracking,
    IReadOnlyList<string> Warnings);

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
    int Candidates, int Deferred, int Enrolled, int Vanished, int EnrolledThenVanished, int RejectedTotal,
    RejectedByRuleDto RejectedByRule);

public sealed record RejectedByRuleDto(int OverSubscriberCap, int SubscribersHidden, int AgeUndeterminable,
    int StratumFull, int TooOld, int NeverReachedMinimumUploads, int EvaluationError, int Unclassified);

/// <summary>Slice 3 tracking for the active source. Enrolled-then-vanished channels are per stratum, not here.</summary>
public sealed record TrackingStatusDto(TrackedVideosDto Videos, IReadOnlyList<OutcomeCountDto> Outcomes,
    int PendingConfirmChecks, int ExistsButNoStats, int PoorCoverageChannels, int PublishTimeMismatches,
    int ChannelTrackingOpen, int ChannelTrackingClosed, ExistenceBacklogDto ExistenceBacklog);

public sealed record TrackedVideosDto(int Tracking, int Finished, int Vanished, int Reappeared);

public sealed record OutcomeCountDto(int Day, ReadingStatus Status, int Count);

/// <summary>Rows past the existence sweep's cutoff, per clock. Videos of every non-vanished status are counted,
/// so a video stuck in Tracking (which the sweep leaves to tracking) still shows.</summary>
public sealed record ExistenceBacklogDto(int VideoConfirmation, int VideoMetadata, int VideoFlags, int VideoText,
    int ChannelConfirmation, int ChannelMetadata);
