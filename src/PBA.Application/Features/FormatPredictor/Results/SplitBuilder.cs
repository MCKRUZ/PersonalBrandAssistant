using System.Globalization;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>The enrolled channels of the chosen epoch, judged at the chosen level, at every level, and with late
/// readings treated as missing.</summary>
public sealed record SplitInputs(
    IReadOnlyList<JudgedChannel> AtLevel, IReadOnlyDictionary<long, IReadOnlyList<JudgedChannel>> ByLevel,
    IReadOnlyList<JudgedChannel> OnTimeOnly);

/// <summary>
/// Plan 4.7's splits. Each row is an unpooled headline rate with its own n and exclusions; a split never names a
/// best format and never runs the spread test. Both Shorts views keep every channel, failures included: by the
/// format's expected length, and by the channel's own videos with a "posted nothing" row.
/// </summary>
public static class SplitBuilder
{
    private const string Unpooled = "Unpooled ranges. Splits never name a best format.";

    public static IReadOnlyList<SplitDto> Build(SplitInputs inputs, IReadOnlyList<FormatDefinition> formats,
        IReadOnlyList<double> paceBands, long level) =>
    [
        ByExpectedLength(inputs.AtLevel, formats),
        ByChannelLength(inputs.AtLevel),
        new SplitDto("By level", $"Every level we read. {ResultsWording.Views(level)} is the one shown above. {Unpooled}",
            [.. inputs.ByLevel.OrderBy(p => p.Key).Select(p => Row($"{ResultsWording.Views(p.Key)} views", p.Value))]),
        new SplitDto("On-time readings only", $"Late readings treated as missing (Q9). {Unpooled}",
            [Row("Late readings counted", inputs.AtLevel), Row("On-time readings only", inputs.OnTimeOnly)]),
        ByPace(inputs.AtLevel, paceBands),
    ];

    private static SplitDto ByExpectedLength(IReadOnlyList<JudgedChannel> channels, IReadOnlyList<FormatDefinition> formats)
    {
        var lengthOf = formats.ToDictionary(f => f.Id, f => f.ExpectedLength);
        (FormatLength Length, string Label)[] groups =
            [(FormatLength.LikelyShort, "Shorts formats"), (FormatLength.Long, "Long-video formats"), (FormatLength.Either, "Either-length formats")];
        return new SplitDto("Shorts and long videos, by format", $"By each format's expected length. {Unpooled}",
            [.. groups.Select(g => Row(g.Label, [.. channels.Where(c => lengthOf.GetValueOrDefault(c.Channel.FormatId) == g.Length)]))]);
    }

    private static SplitDto ByChannelLength(IReadOnlyList<JudgedChannel> channels)
    {
        (ChannelLength Length, string Label)[] groups =
        [
            (ChannelLength.Shorts, "Mostly Shorts"), (ChannelLength.Long, "Mostly long videos"), (ChannelLength.Mixed, "Mixed"),
            (ChannelLength.Unknown, "Length unknown"), (ChannelLength.PostedNothing, "Posted nothing"),
        ];
        return new SplitDto("Shorts and long videos, by channel",
            $"By more than half of each channel's settled videos; an exact half is mixed. {Unpooled}",
            [.. groups.Select(g => Row(g.Label, [.. channels.Where(c => c.Result!.Length == g.Length)]))]);
    }

    private static SplitDto ByPace(IReadOnlyList<JudgedChannel> channels, IReadOnlyList<double> bands)
    {
        string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        var labels = new List<string> { $"Under {N(bands[0])} a week" };
        labels.AddRange(bands.Zip(bands.Skip(1)).Select(p => $"{N(p.First)} to {N(p.Second)} a week"));
        labels.Add($"Over {N(bands[^1])} a week");

        var rows = labels.Select((label, i) =>
            Row(label, [.. channels.Where(c => c.Channel.UploadsPerWeekAtEnrolment is { } v && Band(v, bands) == i)])).ToList();
        rows.Add(Row("Not recorded", [.. channels.Where(c => c.Channel.UploadsPerWeekAtEnrolment is null)]));
        return new SplitDto("Posting pace at enrolment", $"Uploads per week when the channel was enrolled (Q20). {Unpooled}", rows);
    }

    /// <summary>Under the first cut point is band 0; up to and including each next cut point is the next band;
    /// above the last is the last band. With [1, 3]: under 1, 1 to 3, over 3.</summary>
    public static int Band(double value, IReadOnlyList<double> bands)
    {
        if (value < bands[0])
        {
            return 0;
        }

        for (var i = 1; i < bands.Count; i++)
        {
            if (value <= bands[i])
            {
                return i;
            }
        }

        return bands.Count;
    }

    private static SplitRowDto Row(string label, IReadOnlyList<JudgedChannel> channels) =>
        new(label, RateCounting.Unpooled([.. channels.Select(c => c.Result!)], RateWay.Headline));
}
