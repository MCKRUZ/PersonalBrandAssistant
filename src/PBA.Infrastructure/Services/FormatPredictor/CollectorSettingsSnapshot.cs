using System.Globalization;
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
        ["Source"] = o.Source.ToString(),
        ["DerivedMetricsApproved"] = Flag(o.DerivedMetricsApproved),
        ["ApprovalReferenceSet"] = Flag(!string.IsNullOrWhiteSpace(o.ApprovalReference)),
        ["SharedDailyUnits"] = Number(o.Quota.SharedDailyUnits),
        ["SearchDailyCalls"] = Number(o.Quota.SearchDailyCalls),
        ["BatchGetStatsDailyCalls"] = Number(o.Quota.BatchGetStatsDailyCalls),
        ["LabellingEnabled"] = Flag(o.Labelling.Enabled),
        ["LabellingMaxCallsPerDay"] = Number(o.Labelling.MaxCallsPerDay),
        ["VanishAfterMisses"] = Number(o.Tracking.VanishAfterMisses),
        ["MinHoursBetweenMisses"] = Number(o.Tracking.MinHoursBetweenMisses),
    };

    private static string Flag(bool value) => value ? "true" : "false";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
