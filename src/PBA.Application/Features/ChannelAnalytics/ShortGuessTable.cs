using PBA.Application.Features.ChannelAnalytics.Dtos;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Application.Features.FormatPredictor.Tracking;

namespace PBA.Application.Features.ChannelAnalytics;

/// <summary>
/// The Short-guess check's table, as a pure function. The guess is the study's own rule (LikelyShortRule), so the
/// table measures exactly what the study does. Only SHORTS and VIDEO_ON_DEMAND are compared with the guess.
/// </summary>
public static class ShortGuessTable
{
    public const string Shorts = "SHORTS";
    public const string OnDemand = "VIDEO_ON_DEMAND";
    public const string LiveStream = "LIVE_STREAM";
    public const string Story = "STORY";

    public sealed record Inputs(
        IReadOnlyList<string> Uploads, bool UploadsCapped, IReadOnlyList<(string VideoId, string ContentType)> Reported,
        IReadOnlyDictionary<string, int?> Lengths, int MaxSeconds, DateOnly From, DateOnly To, DateTimeOffset Now);

    public static ShortGuessCheckDto Build(Inputs i)
    {
        var reported = i.Reported.GroupBy(r => r.VideoId, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var reportedIds = reported.Select(r => r.VideoId).ToHashSet(StringComparer.Ordinal);
        var compared = reported.Where(r => r.ContentType is Shorts or OnDemand)
            .Select(r => (IsShort: r.ContentType == Shorts,
                Guess: LikelyShortRule.IsLikelyShort(i.Lengths.GetValueOrDefault(r.VideoId), i.MaxSeconds)))
            .ToList();
        int Count(bool isShort, bool guess) => compared.Count(c => c.IsShort == isShort && c.Guess == guess);
        var counts = new ShortGuessCountsDto(Count(true, true), Count(false, true), Count(true, false), Count(false, false));
        int OfType(string type) => reported.Count(r => r.ContentType == type);

        return new ShortGuessCheckDto(i.MaxSeconds, i.From, i.To, i.Uploads.Count, i.UploadsCapped, reported.Count,
            i.Uploads.Count(id => !reportedIds.Contains(id)), counts,
            Error(counts.ShortsGuessedShort + counts.LongGuessedShort, counts.LongGuessedShort),
            Error(counts.ShortsGuessedLong + counts.LongGuessedLong, counts.ShortsGuessedLong),
            OfType(LiveStream), OfType(Story), reported.Count(r => r.ContentType is not (Shorts or OnDemand or LiveStream or Story)),
            compared.Count(c => c.Guess is null), Limits(i), i.Now);
    }

    private static ShortGuessErrorDto Error(int videos, int wrong)
    {
        if (videos == 0)
        {
            return new ShortGuessErrorDto(0, 0, null, null, null);
        }

        var range = Jeffreys.Interval(wrong, videos);
        return new ShortGuessErrorDto(videos, wrong, range.Estimate, range.Low, range.High);
    }

    private static IReadOnlyList<string> Limits(Inputs i)
    {
        List<string> limits =
        [
            $"Only the top {GetShortGuessCheckLimits.TopVideos} videos by views since {i.From:d MMMM yyyy} have an Analytics row. " +
            "Videos without one count as unknown.",
            "This is one channel, the one connected for Analytics. Its videos may not be like the faceless channel's.",
            "Nothing is saved. A repeat within 10 minutes shows the last answer; after that the check asks YouTube again.",
        ];
        if (i.UploadsCapped)
        {
            limits.Add($"Only the newest {i.Uploads.Count:N0} uploads were listed.");
        }

        return limits;
    }
}

/// <summary>The check's fixed reach, shared by the query and the wording.</summary>
public static class GetShortGuessCheckLimits
{
    public const int TopVideos = 200;
    public const int MaxUploadPages = 40;

    /// <summary>Google: data for creatorContentType "is available for dates beginning January 1, 2019".</summary>
    public static readonly DateOnly From = new(2019, 1, 1);
}
