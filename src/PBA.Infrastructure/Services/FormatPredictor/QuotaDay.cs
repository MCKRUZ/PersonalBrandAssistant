using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Google's quota day: the America/Los_Angeles calendar date of an instant. Uses the IANA zone
/// (UTC-7 in summer, UTC-8 in winter) because the ledger aims to be accurate; the upload pacer's fixed
/// UTC-8 is deliberately not copied (its goal is to roll the day over late).
/// </summary>
public static class QuotaDay
{
    private static readonly TimeZoneInfo Zone =
        TimeZoneInfo.FindSystemTimeZoneById(FormatPredictorQuotaOptions.QuotaTimeZoneId);

    public static DateOnly For(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>The instant the quota day began: midnight Pacific. Never in a daylight-saving gap or overlap,
    /// because Pacific transitions happen at 02:00.</summary>
    public static DateTimeOffset StartOf(DateOnly day) =>
        new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Zone), TimeSpan.Zero);
}
