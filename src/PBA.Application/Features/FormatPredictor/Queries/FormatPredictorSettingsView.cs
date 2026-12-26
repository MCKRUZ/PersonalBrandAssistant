using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>
/// The configuration and clock facts the status query needs, as plain values. Mapped from FormatPredictorOptions
/// (Infrastructure) by FormatPredictorSettingsReader, so the Application layer never references Infrastructure.
/// The approval reference itself is never carried, only whether one is set. Now, the quota day, its starting
/// instant (midnight Pacific) and the tracking thresholds come from one clock read, so the tracking block's
/// cutoffs match the ones the collector steps compute.
/// </summary>
public sealed record FormatPredictorSettingsView(
    bool Enabled, bool DerivedMetricsApproved, bool HasApprovalReference, bool ConfirmApprovalRevoked,
    FormatPredictorSource Source, DateOnly CurrentQuotaDay,
    int SharedDailyUnits, int SearchDailyCalls, int BatchGetStatsDailyCalls, int StratumTarget,
    DateTimeOffset Now, DateTimeOffset QuotaDayStartedAt, TrackingThresholds Tracking, LabellingSettingsView Labelling,
    ResultsSettingsView Results, LiveWeekSettingsView LiveWeek, ModelsSettingsView Models);

/// <summary>What the live-week block needs: the last seven quota days, oldest first and ending today, each with its
/// Pacific start and end (so the block needs no time zone of its own), and Google's own daily limit per bucket.</summary>
/// <summary>Slice 7's model settings (plan Q37, Q40, Q41).</summary>
public sealed record ModelsSettingsView(
    int AsOfDaysA, int AsOfDaysB, int EarlyDays, int EarlyVideos, int LabelWaitDays, int MinTrainingChannels,
    int MinTrainingSuccesses, double LabelShareRequired, int MinScoredChannels, double RangeTail, int TestCloseDays,
    int GraceDays, int Refits, int Seed);

public sealed record LiveWeekSettingsView(IReadOnlyList<QuotaDayWindow> Days,
    int SharedGoogleLimit, int SearchGoogleLimit, int BatchGetStatsGoogleLimit);

/// <summary>One quota day and the instants it runs between: [Start, End).</summary>
public sealed record QuotaDayWindow(DateOnly Day, DateTimeOffset Start, DateTimeOffset End);

/// <summary>The labelling settings the hand-check and the status report need. TitleKeptDays is the text clock
/// as retention applies it (the limit minus the safety margin), so the page can show when a title goes.</summary>
public sealed record LabellingSettingsView(bool Enabled, string LabellerVersion, int MaxCallsPerDay, int CheckSize, int TitleKeptDays);

/// <summary>Slice 5 thresholds, mapped from FormatPredictor:Results, plus how long derived rows are kept: days
/// before approval (after the safety margin) and months once approved.</summary>
public sealed record ResultsSettingsView(
    double PoorCoverageShare, double MissingShareLimit, double SpreadTestAlpha, double BestFormatProbability,
    double GoodBetThreshold, IReadOnlyList<double> PaceBands, int Draws, int BootstrapRuns,
    int UnapprovedKeptDays, int ApprovedKeptMonths);
