using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Configuration;

/// <summary>
/// Stops the app on a Format Predictor setting that could keep YouTube data past policy, mass-delete
/// history, overspend quota, or put fixture rows in the prod database. The first validated options class
/// in the repo: a bad value fails startup instead of being silently honoured.
/// </summary>
/// <param name="readYouTubeApiKey">Reads Publishing:YouTube:ApiKey through IConfiguration, not
/// YouTubeOAuthOptions, whose required fields a fixture-only host doesn't set.</param>
public sealed class FormatPredictorOptionsValidator(
    IHostEnvironment environment,
    Func<string, TimeZoneInfo> resolveTimeZone,
    Func<string?> readYouTubeApiKey) : IValidateOptions<FormatPredictorOptions>
{
    private const int PolicyDays = 30;
    private const int PolicyMonths = 36;
    private const int GoogleBatchGetStatsPerMinute = 600;
    private const string Prefix = FormatPredictorOptions.SectionName;

    public ValidateOptionsResult Validate(string? name, FormatPredictorOptions options)
    {
        var failures = new List<string>();
        ValidateRetention(options.Retention, failures);
        ValidateQuota(options.Quota, failures);
        ValidateTracking(options.Tracking, options.Retention, failures);
        FormatPredictorLabellingValidation.Validate(options.Labelling, failures);
        FormatPredictorResultsValidation.Validate(options.Results, failures);
        FormatPredictorModelsValidation.Validate(options.Models, options.Tracking, failures);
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

        if (q.BatchGetStatsPerMinute is < 1 or > GoogleBatchGetStatsPerMinute)
        {
            failures.Add($"{Prefix}:Quota:BatchGetStatsPerMinute must be between 1 and {GoogleBatchGetStatsPerMinute} "
                         + $"(Google's per-minute limit); was {q.BatchGetStatsPerMinute}.");
        }
    }

    private static void ValidateTracking(
        FormatPredictorTrackingOptions t, FormatPredictorRetentionOptions r, List<string> failures)
    {
        ValidateTrackingRanges(t, failures);
        ValidateReadingDays(t, failures);
        ValidateRecheck(t, r, failures);
        ValidateEpochs(t, failures);
        ValidateLevels(t, failures);
    }

    private static void ValidateTrackingRanges(FormatPredictorTrackingOptions t, List<string> failures)
    {
        // VanishAfterMisses 1 would let one false omission delete history; 12 hours stops two misses an hour
        // apart across Pacific midnight from counting as two days.
        (string Name, int Value, int Floor)[] floors =
        [
            (nameof(t.ObservationDays), t.ObservationDays, 1), (nameof(t.UploadsGraceDays), t.UploadsGraceDays, 0),
            (nameof(t.EarlyReadingDay), t.EarlyReadingDay, 1), (nameof(t.ReadingDay), t.ReadingDay, 1),
            (nameof(t.LateToleranceDays), t.LateToleranceDays, 1),
            (nameof(t.LikelyShortMaxSeconds), t.LikelyShortMaxSeconds, 1),
            (nameof(t.VanishAfterMisses), t.VanishAfterMisses, 2),
            (nameof(t.MinHoursBetweenMisses), t.MinHoursBetweenMisses, 12),
            (nameof(t.ExistenceRecheckDays), t.ExistenceRecheckDays, 1),
        ];
        foreach (var (name, value, floor) in floors.Where(f => f.Value < f.Floor))
        {
            failures.Add($"{Prefix}:Tracking:{name} must be >= {floor}; was {value}.");
        }
    }

    private static void ValidateReadingDays(FormatPredictorTrackingOptions t, List<string> failures)
    {
        if (t.EarlyReadingDay + t.LateToleranceDays >= t.ReadingDay)
        {
            failures.Add($"{Prefix}:Tracking:ReadingDay ({t.ReadingDay}) must be above EarlyReadingDay "
                         + $"({t.EarlyReadingDay}) plus LateToleranceDays ({t.LateToleranceDays}): the early window "
                         + "must close before the reading day begins.");
        }
    }

    private static void ValidateRecheck(
        FormatPredictorTrackingOptions t, FormatPredictorRetentionOptions r, List<string> failures)
    {
        // Retention deletes at limit minus the margin (RetentionPolicy.DaysBack), so the sweep must refresh sooner.
        (string Clock, int Days)[] clocks =
        [
            (nameof(r.ConfirmationDays), r.ConfirmationDays), (nameof(r.MetadataDays), r.MetadataDays),
            (nameof(r.TextDays), r.TextDays),
        ];
        foreach (var (clock, days) in clocks.Where(c => t.ExistenceRecheckDays >= c.Days - r.SafetyMarginDays))
        {
            failures.Add($"{Prefix}:Tracking:ExistenceRecheckDays ({t.ExistenceRecheckDays}) must be below "
                         + $"Retention:{clock} ({days}) minus SafetyMarginDays ({r.SafetyMarginDays}): rows would "
                         + "expire before the sweep refreshes them.");
        }
    }

    private static void ValidateEpochs(FormatPredictorTrackingOptions t, List<string> failures)
    {
        var epochs = t.ViewCountEpochsOrDefault();
        if (epochs.Zip(epochs.Skip(1)).Any(pair => pair.First >= pair.Second))
        {
            failures.Add($"{Prefix}:Tracking:ViewCountEpochs must be sorted ascending with no duplicates.");
        }
    }

    private static void ValidateLevels(FormatPredictorTrackingOptions t, List<string> failures)
    {
        var levels = t.LevelsOrDefault();
        if (levels.Count != 3)
        {
            failures.Add($"{Prefix}:Tracking:Levels must hold exactly 3 levels; had {levels.Count}.");
        }

        if (levels.Any(level => level <= 0))
        {
            failures.Add($"{Prefix}:Tracking:Levels must all be above 0.");
        }

        if (levels.Zip(levels.Skip(1)).Any(pair => pair.First >= pair.Second))
        {
            failures.Add($"{Prefix}:Tracking:Levels must be strictly ascending.");
        }
    }

    private void ValidateGates(FormatPredictorOptions o, List<string> failures)
    {
        if (o.DerivedMetricsApproved && string.IsNullOrWhiteSpace(o.ApprovalReference))
        {
            failures.Add($"{Prefix}:ApprovalReference is required when DerivedMetricsApproved is true.");
        }

        // Checked even while disabled: turning the feature on must not be what reveals a missing key. A blank
        // key counts as missing, because compose passes an unset YOUTUBE_API_KEY as an empty string.
        if (o.Source == FormatPredictorSource.YouTubeApi && string.IsNullOrWhiteSpace(readYouTubeApiKey()))
        {
            failures.Add($"{Prefix}:Source YouTubeApi needs Publishing:YouTube:ApiKey (YOUTUBE_API_KEY), and it is not set.");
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
