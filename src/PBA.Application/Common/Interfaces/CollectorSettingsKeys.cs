namespace PBA.Application.Common.Interfaces;

/// <summary>The keys of the settings snapshot stored on each pass record, written by the collector and read by the
/// live-week report, so a day is shown against the budgets it actually ran under.</summary>
public static class CollectorSettingsKeys
{
    public const string Source = "Source";
    public const string DerivedMetricsApproved = "DerivedMetricsApproved";
    public const string ApprovalReferenceSet = "ApprovalReferenceSet";
    public const string SharedDailyUnits = "SharedDailyUnits";
    public const string SearchDailyCalls = "SearchDailyCalls";
    public const string BatchGetStatsDailyCalls = "BatchGetStatsDailyCalls";
    public const string LabellingEnabled = "LabellingEnabled";
    public const string LabellingMaxCallsPerDay = "LabellingMaxCallsPerDay";
    public const string VanishAfterMisses = "VanishAfterMisses";
    public const string MinHoursBetweenMisses = "MinHoursBetweenMisses";
}
