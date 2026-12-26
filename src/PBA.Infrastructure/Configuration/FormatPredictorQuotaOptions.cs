namespace PBA.Infrastructure.Configuration;

/// <summary>The Format Predictor's own quota ceilings, kept below Google's limits. The predictor meters only
/// its own calls; the shared bucket's remaining 6,000 units are left for publishing and the analytics poller.</summary>
public sealed class FormatPredictorQuotaOptions
{
    /// <summary>Google resets quota at Pacific midnight, so the ledger's day is this zone's calendar date.
    /// The upload pacer's fixed UTC-8 is deliberately not copied: the ledger aims to be accurate, not late.</summary>
    public const string QuotaTimeZoneId = "America/Los_Angeles";

    public int SharedDailyUnits { get; init; } = 4000;
    public int SearchDailyCalls { get; init; } = 90;
    public int BatchGetStatsDailyCalls { get; init; } = 5000;

    /// <summary>Google allows 600 videos.batchGetStats calls a minute. The pacer waits before the quota guard,
    /// so a burst never trips the limit.</summary>
    public int BatchGetStatsPerMinute { get; init; } = 600;

    public int SharedGoogleLimit { get; init; } = 10000;
    public int SearchGoogleLimit { get; init; } = 100;
    public int BatchGetStatsGoogleLimit { get; init; } = 10000;
}
