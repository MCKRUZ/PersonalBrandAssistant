namespace PBA.Infrastructure.Configuration;

/// <summary>Discovery settings (slice 2).</summary>
public sealed class FormatPredictorDiscoveryOptions
{
    /// <summary>search.list window: videos published in the last N days, always in date order.</summary>
    public int PublishedWithinDays { get; init; } = 7;
}
