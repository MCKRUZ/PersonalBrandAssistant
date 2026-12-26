using System.Globalization;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The budgets and switches a pass ran under, stored on its record so one day can be shown to have run on one set
/// of settings. Holds no key and no approval reference, only whether one is set.
/// </summary>
public static class CollectorSettingsSnapshot
{
    public static IReadOnlyDictionary<string, string> Of(FormatPredictorOptions o) => new Dictionary<string, string>
    {
        [CollectorSettingsKeys.Source] = o.Source.ToString(),
        [CollectorSettingsKeys.DerivedMetricsApproved] = Flag(o.DerivedMetricsApproved),
        [CollectorSettingsKeys.ApprovalReferenceSet] = Flag(!string.IsNullOrWhiteSpace(o.ApprovalReference)),
        [CollectorSettingsKeys.SharedDailyUnits] = Number(o.Quota.SharedDailyUnits),
        [CollectorSettingsKeys.SearchDailyCalls] = Number(o.Quota.SearchDailyCalls),
        [CollectorSettingsKeys.BatchGetStatsDailyCalls] = Number(o.Quota.BatchGetStatsDailyCalls),
        [CollectorSettingsKeys.LabellingEnabled] = Flag(o.Labelling.Enabled),
        [CollectorSettingsKeys.LabellingMaxCallsPerDay] = Number(o.Labelling.MaxCallsPerDay),
        [CollectorSettingsKeys.VanishAfterMisses] = Number(o.Tracking.VanishAfterMisses),
        [CollectorSettingsKeys.MinHoursBetweenMisses] = Number(o.Tracking.MinHoursBetweenMisses),
    };

    private static string Flag(bool value) => value ? "true" : "false";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
