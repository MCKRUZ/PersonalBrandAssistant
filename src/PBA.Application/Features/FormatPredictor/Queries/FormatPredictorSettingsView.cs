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
    ResultsSettingsView Results);

/// <summary>The labelling settings the hand-check and the status report need. TitleKeptDays is the text clock
/// as retention applies it (the limit minus the safety margin), so the page can show when a title goes.</summary>
public sealed record LabellingSettingsView(bool Enabled, string LabellerVersion, int MaxCallsPerDay, int CheckSize, int TitleKeptDays);

/// <summary>Slice 5 thresholds, mapped from FormatPredictor:Results, plus how long derived rows are kept: days
/// before approval (after the safety margin) and months once approved.</summary>
public sealed record ResultsSettingsView(
    double PoorCoverageShare, double MissingShareLimit, double SpreadTestAlpha, double BestFormatProbability,
    double GoodBetThreshold, IReadOnlyList<double> PaceBands, int Draws, int BootstrapRuns,
    int UnapprovedKeptDays, int ApprovedKeptMonths);
