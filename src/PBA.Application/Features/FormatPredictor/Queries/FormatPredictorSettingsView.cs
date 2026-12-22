using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>
/// The configuration and clock facts the status query needs, as plain values. Mapped from FormatPredictorOptions
/// (Infrastructure) by FormatPredictorSettingsReader, so the Application layer never references Infrastructure.
/// The approval reference itself is never carried, only whether one is set.
/// </summary>
public sealed record FormatPredictorSettingsView(
    bool Enabled, bool DerivedMetricsApproved, bool HasApprovalReference, bool ConfirmApprovalRevoked,
    FormatPredictorSource Source, DateOnly CurrentQuotaDay,
    int SharedDailyUnits, int SearchDailyCalls, int BatchGetStatsDailyCalls, int StratumTarget);
