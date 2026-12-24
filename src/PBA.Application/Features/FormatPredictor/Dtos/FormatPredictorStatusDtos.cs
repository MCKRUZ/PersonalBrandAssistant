using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Dtos;

public sealed record FormatPredictorStatusDto(
    string CountsLabel, FlagsDto Flags, QuotaStatusDto Quota, RetentionStatusDto Retention,
    CollectorHealthDto Collector, IReadOnlyList<StratumCountsDto> Strata, TrackingStatusDto Tracking,
    LabellingStatusDto OurLabels, CollectorSettingsDto Settings, LiveWeekDto LiveWeek, IReadOnlyList<string> Warnings);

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
    int Candidates, int Enrolled, int Vanished, int EnrolledThenVanished, int RejectedTotal,
    RejectedByRuleDto RejectedByRule);

public sealed record RejectedByRuleDto(int OverSubscriberCap, int SubscribersHidden, int AgeUndeterminable,
    int StratumFull, int TooOld, int EvaluationError, int Unclassified);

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

/// <summary>Slice 4 labelling for the active source and the current labeller version. "Our labels": the tags this
/// app gave, not anything YouTube says. OldestPendingHours is null when nothing is pending.</summary>
public sealed record LabellingStatusDto(string LabellerVersion, bool Enabled, bool VersionRecorded, bool PromptDrift,
    int CallsToday, int MaxCallsPerDay, double? OldestPendingHours, LabelledVideosDto Videos,
    ChannelFormatsDto Channels, LabelChecksDto Checks);

/// <summary>Non-vanished videos. Labelled carries a format and NoneOfThese does not; the two don't overlap.
/// Pending: ready for the labeller. AwaitingLength: titled, but its length comes with its first stats reading, a
/// pass later. AwaitingText: no title fetched yet. TextGoneUnlabelled: a title was fetched but expired before labelling, so it
/// counts as a failure. TitleChanged: labelled, then renamed, so the label describes an older title.</summary>
public sealed record LabelledVideosDto(int Labelled, int NoneOfThese, int Pending, int Exhausted, int AwaitingLength, int AwaitingText,
    int TextGoneUnlabelled, int TitleChanged);

/// <summary>Enrolled channels by their labelled format. StratumMismatch counts Assigned channels whose format differs
/// from the search that found them.</summary>
public sealed record ChannelFormatsDto(int Assigned, int None, int Mixed, int TooFewLabels, int StratumMismatch);

/// <summary>The current version's hand-checks. The open one shows progress only.</summary>
public sealed record LabelChecksDto(int Samples, LabelCheckProgressDto? Open, IReadOnlyList<LabelCheckClosedDto> Closed);

public sealed record LabelCheckProgressDto(Guid Id, int Size, int Answered);

public sealed record LabelCheckClosedDto(Guid Id, DateTimeOffset ClosedAt, LabelCheckGate? Gate);
