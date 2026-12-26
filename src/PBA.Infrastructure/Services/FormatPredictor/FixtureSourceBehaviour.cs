using System.Collections.Frozen;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Per-source knobs for the video answers of <see cref="FixturePublicChannelDataSource"/>: cases that are
/// fixture behaviour rather than world traits. Build sets with <c>ToFrozenSet(StringComparer.Ordinal)</c>.
/// </summary>
public sealed record FixtureSourceBehaviour
{
    private static readonly FrozenSet<string> Empty = Array.Empty<string>().ToFrozenSet(StringComparer.Ordinal);

    public static FixtureSourceBehaviour Default { get; } = new();

    /// <summary>Applies to both video methods. A batch with at least one returned id is always a success.</summary>
    public AllOmittedBatchMode AllOmittedBatch { get; init; } = AllOmittedBatchMode.EmptyList;

    /// <summary>Left out of stats, still returned by details and listed on uploads pages: unlisted, premiere or
    /// live videos that exist but have no stats.</summary>
    public IReadOnlySet<string> StatsWithheldVideoIds { get; init; } = Empty;

    /// <summary>Left out of details. A video in both sets looks deleted to tracking but stays on uploads pages.</summary>
    public IReadOnlySet<string> DetailsWithheldVideoIds { get; init; } = Empty;

    /// <summary>Any stats or details batch containing one of these ids fails with Upstream.</summary>
    public IReadOnlySet<string> FailingVideoIds { get; init; } = Empty;

    /// <summary>
    /// When set, an uploads list with no public video answers NotFound instead of an empty page. YouTube's answer for an
    /// empty uploads list is unverified (slice 8 plan, 4.2), so the owner's new channels are tested against both.
    /// </summary>
    public bool EmptyUploadsListNotFound { get; init; }
}
