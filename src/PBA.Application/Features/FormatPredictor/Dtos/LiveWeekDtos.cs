using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Dtos;

/// <summary>
/// Slice 6: the last seven quota days of the active source, each judged against points 2 to 6 of Q26 (plan slice 6,
/// section 2), and a projection of tracking's cost to full scale. Point 1, Google's own project-wide count, can only
/// be read in the Cloud Console; <see cref="Point1Note"/> says so beside the verdicts.
/// </summary>
public sealed record LiveWeekDto(string Label, string Point1Note, IReadOnlyList<LiveDayDto> Days, LiveProjectionDto Projection);

/// <summary>
/// One quota day. <see cref="Passes"/> holds only when <see cref="FailingPoints"/> is empty. Return rates are the share
/// of distinct requested IDs that came back (one minus the omission rate), null when no batch call was answered.
/// </summary>
public sealed record LiveDayDto(
    DateOnly QuotaDay,
    IReadOnlyList<LiveBucketUseDto> Buckets,
    LiveCallsDto Calls,
    int Attempts,
    int RetentionRefusals,
    IReadOnlyList<LiveStepDto> Steps,
    double? BatchGetStatsReturnRate,
    double? VideosListReturnRate,
    int SearchCalls,
    int SearchHits,
    int NewChannelsFound,
    int ChannelsEnrolled,
    bool Passes,
    IReadOnlyList<string> FailingPoints);

/// <summary>Units (or calls) the predictor used in one bucket, against our own budget and Google's daily limit.</summary>
public sealed record LiveBucketUseDto(QuotaBucket Bucket, int Used, int OurBudget, int GoogleLimit);

/// <summary>Ledger rows by outcome. Reserved rows are calls that never recorded an answer (a crash mid-call).</summary>
public sealed record LiveCallsDto(int Succeeded, int Failed, int QuotaExceeded, int RateLimited, int Reserved);

/// <summary>
/// One step's day: its last ending (from the latest attempt that ran it) with that attempt's due and done counts,
/// how often it ended each way across the day's attempts, and the refusals by our own ceiling. A step that never
/// ran that day has no row.
/// </summary>
public sealed record LiveStepDto(string Step, string LastEnding, int Due, int Done, int Refusals,
    IReadOnlyDictionary<string, int> EndingsAcrossAttempts);

/// <summary>
/// Measured cost of tracking per tracked channel, scaled to <see cref="FullScaleChannels"/>, plus two parts a week
/// can't measure, worked out by arithmetic: the existence sweep (it re-checks each row every
/// <see cref="ExistenceRecheckDays"/> days) and enrolment (a one-off cost per channel). Null where the week holds no
/// data to measure from.
/// </summary>
public sealed record LiveProjectionDto(
    string Label,
    int FullScaleChannels,
    int TrackedChannels,
    int DaysMeasured,
    double? TrackingSharedUnitsPerChannelPerDay,
    double? TrackingSharedUnitsPerDayAtFullScale,
    double? TrackingBatchGetStatsCallsPerDayAtFullScale,
    int ExistenceRecheckDays,
    double? VideosPerTrackedChannel,
    double? SweepSharedUnitsPerDayEstimate,
    double? SweepBatchGetStatsCallsPerDayEstimate,
    double? EnrolmentSharedUnitsPerEnrolledChannel);

/// <summary>Every setting slice 6 switches during the run, so the runbook can confirm a change arrived. The
/// approval reference itself is never shown, only whether one is set (in the flags block).</summary>
public sealed record CollectorSettingsDto(
    FormatPredictorSource Source, bool Enabled, bool DerivedMetricsApproved,
    int SharedDailyUnits, int SearchDailyCalls, int BatchGetStatsDailyCalls,
    bool LabellingEnabled, int LabellingMaxCallsPerDay, int VanishAfterMisses, int MinHoursBetweenMisses);
