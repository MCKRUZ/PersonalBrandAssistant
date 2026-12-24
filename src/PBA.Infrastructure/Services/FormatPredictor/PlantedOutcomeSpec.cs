namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Slice 5: a world whose channel results are fixed before the collector runs, so the results page can be checked
/// against the truth. Every channel posts one discovery video in the days before the anchor and its window videos
/// after it, so a collector whose first pass runs at the anchor enrols every eligible channel on that pass.
/// A planted success always posts at least two window videos, all above the level, and never vanishes; quits and
/// vanishes are drawn only among planted failures, whose videos all stay below the level. The planted rate is then
/// exactly the headline rate among channels that are not planted missing.
/// </summary>
public sealed record PlantedOutcomeSpec
{
    /// <summary>One rate per query, in the order of <see cref="SyntheticWorldSpec.Queries"/>.</summary>
    public required IReadOnlyList<double> SuccessRates { get; init; }

    /// <summary>The view count a success must pass by its day-N reading.</summary>
    public required long Level { get; init; }

    /// <summary>Drawn for every channel, before its result: all its window videos have their stats withheld.</summary>
    public double MissingFraction { get; init; } = 0.1;

    /// <summary>Among planted failures: posts no more videos, or one, so it has fewer than three uploads.</summary>
    public double QuitFraction { get; init; } = 0.15;

    /// <summary>Among planted failures that did not quit: the channel vanishes during its window.</summary>
    public double VanishFraction { get; init; } = 0.1;

    /// <summary>Window videos of a channel that did not quit.</summary>
    public (int Min, int Max) WindowVideos { get; init; } = (2, 6);

    /// <summary>The discovery video is published up to this many days before the anchor, and at least half a day.</summary>
    public double DiscoveryLeadDays { get; init; } = 6;

    /// <summary>Window videos are published between one day and this many days after the anchor.</summary>
    public int WindowSpanDays { get; init; } = 50;
}
