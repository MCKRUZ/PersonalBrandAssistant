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
    DateTimeOffset Now, DateTimeOffset QuotaDayStartedAt, TrackingThresholds Tracking);
