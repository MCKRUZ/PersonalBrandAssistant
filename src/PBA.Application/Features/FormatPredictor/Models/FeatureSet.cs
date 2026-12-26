using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// Turns a snapshot into the numbers a model reads (slice 7 plan 3.2). Raw values come out with missing ones as
/// null; <see cref="Imputation"/> fills them at the freeze. The format enters as one column per frozen format.
/// Column order is fixed by <see cref="Version"/>: a change here needs a new version.
/// </summary>
public static class FeatureSet
{
    public const string Version = "fs-1";

    // Pace, uploads seen, age, Shorts share, then story-type shares (the first type is the baseline and left out).
    private static readonly StoryType[] MixTypes = [.. Enum.GetValues<StoryType>().Skip(1)];
    public const int FirstMixColumn = 4;

    public static int ColumnsFor(FormatModelKind kind) => kind switch
    {
        FormatModelKind.A => 4 + MixTypes.Length,
        FormatModelKind.B => 4 + MixTypes.Length + 2,
        _ => 0,
    };

    /// <summary>Raw values for A or B; A0 and B1 read the format alone. Labels from versions outside the accepted set
    /// are treated as missing; a null set accepts every version (fixture rows, which are exempt from the gate).</summary>
    public static double?[] Raw(SnapshotFeatures f, FormatModelKind kind, IReadOnlySet<string>? accepted)
    {
        if (kind is not (FormatModelKind.A or FormatModelKind.B))
        {
            return [];
        }
        var values = new List<double?>
        {
            Log(f.UploadsPerWeek), Log(f.UploadsSeen), Log(f.AgeDays), ShortsShare(f.Videos),
        };
        values.AddRange(StoryMix(f.Videos, accepted));
        if (kind == FormatModelKind.B)
        {
            values.Add(Day7Share(f.Videos, v => v.Day7Level1));
            values.Add(Day7Share(f.Videos, v => v.Day7Level2));
        }
        return [.. values];
    }

    /// <summary>Shorts share of the counted videos whose length is known; null when none is.</summary>
    public static double? ShortsShare(IReadOnlyList<SnapshotVideo> videos)
    {
        var known = videos.Where(v => v.LikelyShort is not null).ToList();
        return known.Count == 0 ? null : known.Count(v => v.LikelyShort == true) / (double)known.Count;
    }

    public static bool HasUsableLabel(SnapshotFeatures f, IReadOnlySet<string>? accepted) =>
        f.Videos.Any(v => StoryTypeOf(v, accepted) is not null);

    /// <summary>The video's first label from an accepted version; a null set accepts every version.</summary>
    public static StoryType? StoryTypeOf(SnapshotVideo v, IReadOnlySet<string>? accepted) =>
        v.Labels.FirstOrDefault(l => accepted is null || accepted.Contains(l.LabellerVersion))?.StoryType;

    private static IEnumerable<double?> StoryMix(IReadOnlyList<SnapshotVideo> videos, IReadOnlySet<string>? accepted)
    {
        var types = videos.Select(v => StoryTypeOf(v, accepted)).Where(t => t is not null).ToList();
        return MixTypes.Select(t => types.Count == 0 ? (double?)null : types.Count(x => x == t) / (double)types.Count);
    }

    // A video deleted before day 7 didn't reach the level; a reading missing for any other reason is left out.
    private static double? Day7Share(IReadOnlyList<SnapshotVideo> videos, Func<SnapshotVideo, bool?> flag)
    {
        var read = videos
            .Select(v => v.VanishedBeforeDay7 ? false : flag(v))
            .Where(r => r is not null)
            .ToList();
        return read.Count == 0 ? null : read.Count(r => r == true) / (double)read.Count;
    }

    private static double? Log(double? value) => value is { } v ? Math.Log(1 + Math.Max(0, v)) : null;
}
