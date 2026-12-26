namespace PBA.Application.Features.FormatPredictor.Labelling;

public enum ChannelFormatKind
{
    Assigned,
    None,
    Mixed,
    TooFewLabels
}

/// <summary>A channel's analysed format; FormatId is set only when Kind is Assigned.</summary>
public sealed record ChannelFormat(ChannelFormatKind Kind, Guid? FormatId);

/// <summary>
/// Owner decision Q14: the value at least half of a channel's labelled videos carry, given at least
/// <see cref="MinimumLabels"/> labelled videos. "None of these" (null) is a value. No value reaching half, or two
/// values with equal top counts, is Mixed. Every stored video is already inside the channel's 60-day window
/// (tracking registers no other), so no date filter applies here. Slice 5 reuses this rule.
/// </summary>
public static class ChannelFormatRule
{
    public const int MinimumLabels = 3;

    /// <param name="labels">One entry per labelled video: its format, or null for "none of these".</param>
    public static ChannelFormat Assign(IReadOnlyList<Guid?> labels)
    {
        if (labels.Count < MinimumLabels)
        {
            return new ChannelFormat(ChannelFormatKind.TooFewLabels, null);
        }

        var counts = labels.GroupBy(l => l).Select(g => (Value: g.Key, Count: g.Count()))
            .OrderByDescending(g => g.Count).ToList();
        var top = counts[0];
        var tied = counts.Count > 1 && counts[1].Count == top.Count;
        if (tied || top.Count * 2 < labels.Count)
        {
            return new ChannelFormat(ChannelFormatKind.Mixed, null);
        }

        return top.Value is null
            ? new ChannelFormat(ChannelFormatKind.None, null)
            : new ChannelFormat(ChannelFormatKind.Assigned, top.Value);
    }
}
