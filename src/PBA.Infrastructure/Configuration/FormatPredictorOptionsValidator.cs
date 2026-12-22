using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Configuration;

/// <summary>
/// Stops the app on a Format Predictor setting that could keep YouTube data past policy, mass-delete
/// history, overspend quota, or put fixture rows in the prod database. The first validated options class
/// in the repo: a bad value fails startup instead of being silently honoured.
/// </summary>
public sealed class FormatPredictorOptionsValidator(
    IHostEnvironment environment,
    Func<string, TimeZoneInfo> resolveTimeZone) : IValidateOptions<FormatPredictorOptions>
{
    private const int PolicyDays = 30;
    private const int PolicyMonths = 36;
    private const string Prefix = FormatPredictorOptions.SectionName;

    public ValidateOptionsResult Validate(string? name, FormatPredictorOptions options)
    {
        var failures = new List<string>();
        ValidateRetention(options.Retention, failures);
        ValidateQuota(options.Quota, failures);
        ValidateGates(options, failures);
        ValidateQuotaZone(failures);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateRetention(FormatPredictorRetentionOptions r, List<string> failures)
    {
        // The configured limit may not exceed the 30-day policy; the margin is then subtracted when deleting.
        (string Name, int Days)[] policyClocks =
        [
            (nameof(r.UnapprovedDays), r.UnapprovedDays), (nameof(r.MetadataDays), r.MetadataDays),
            (nameof(r.TextDays), r.TextDays), (nameof(r.ConfirmationDays), r.ConfirmationDays),
        ];
        foreach (var (clock, days) in policyClocks.Where(c => c.Days > PolicyDays))
        {
            failures.Add($"{Prefix}:Retention:{clock} must be <= {PolicyDays} (policy limit); was {days}.");
        }

        if (r.ApprovedMonths is < 1 or > PolicyMonths)
        {
            failures.Add($"{Prefix}:Retention:ApprovedMonths must be between 1 and {PolicyMonths}; was {r.ApprovedMonths}.");
        }

        if (r.SafetyMarginDays < 1)
        {
            failures.Add($"{Prefix}:Retention:SafetyMarginDays must be >= 1; was {r.SafetyMarginDays}.");
        }

        // A margin at or above a clock would put that cutoff at or after "now" and delete every row.
        foreach (var (clock, days) in policyClocks.Append((Name: nameof(r.OwnTableDays), Days: r.OwnTableDays))
                     .Where(c => r.SafetyMarginDays >= c.Days))
        {
            failures.Add($"{Prefix}:Retention:SafetyMarginDays ({r.SafetyMarginDays}) must be below {clock} ({days}).");
        }

        // The approved clock counts calendar months, so its shortest span is 28 days per month (February).
        if (r.ApprovedMonths >= 1 && r.SafetyMarginDays >= r.ApprovedMonths * ShortestMonthDays)
        {
            failures.Add($"{Prefix}:Retention:SafetyMarginDays ({r.SafetyMarginDays}) must be below the shortest "
                         + $"span of ApprovedMonths ({r.ApprovedMonths} x {ShortestMonthDays} days).");
        }
    }

    private const int ShortestMonthDays = 28;

    private static void ValidateQuota(FormatPredictorQuotaOptions q, List<string> failures)
    {
        (string Ceiling, int Value, int Limit)[] ceilings =
        [
            (nameof(q.SharedDailyUnits), q.SharedDailyUnits, q.SharedGoogleLimit),
            (nameof(q.SearchDailyCalls), q.SearchDailyCalls, q.SearchGoogleLimit),
            (nameof(q.BatchGetStatsDailyCalls), q.BatchGetStatsDailyCalls, q.BatchGetStatsGoogleLimit),
        ];
        foreach (var (ceiling, value, limit) in ceilings.Where(c => c.Value > c.Limit))
        {
            failures.Add($"{Prefix}:Quota:{ceiling} must be <= its Google limit {limit}; was {value}.");
        }
    }

    private void ValidateGates(FormatPredictorOptions o, List<string> failures)
    {
        if (o.DerivedMetricsApproved && string.IsNullOrWhiteSpace(o.ApprovalReference))
        {
            failures.Add($"{Prefix}:ApprovalReference is required when DerivedMetricsApproved is true.");
        }

        if (o.Source == FormatPredictorSource.YouTubeApi)
        {
            failures.Add($"{Prefix}:Source YouTubeApi is not available before slice 6; use Fixture.");
        }

        if (o.Enabled && o.Source == FormatPredictorSource.Fixture && environment.IsProduction())
        {
            failures.Add($"{Prefix}:Enabled with Source Fixture is not allowed in Production: fixture rows must never reach the prod database.");
        }
    }

    private void ValidateQuotaZone(List<string> failures)
    {
        try
        {
            resolveTimeZone(FormatPredictorQuotaOptions.QuotaTimeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            failures.Add($"Time zone {FormatPredictorQuotaOptions.QuotaTimeZoneId} cannot be resolved on this host; " +
                         "the Format Predictor's quota day depends on it.");
        }
    }
}
