namespace PBA.Infrastructure.Configuration;

public sealed class DigestOptions
{
    public const string SectionName = "Digest";

    /// <summary>Local time of day (24h) to generate the digest, e.g. "07:00".</summary>
    public string RunAtLocalTime { get; init; } = "07:00";
    public int TopN { get; init; } = 8;

    /// <summary>A brief covers at least this much scoring history, and more when the last brief is older.</summary>
    public int LookbackHours { get; init; } = 24;

    /// <summary>Stories published longer ago than this are never briefed, so adding a feed does not put its
    /// back catalogue in the brief. Keep Clustering:LookbackHours at least as long.</summary>
    public int MaxStoryAgeDays { get; init; } = 7;

    /// <summary>Digest copy is Matt-facing brand prose; use the quality model.</summary>
    public string Model { get; init; } = "google/gemini-3.8-flash";
}
