using System.Globalization;
using Google.Apis.YouTube.v3.Data;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Pure mappings from the YouTube Data API's response types to the predictor's records, shared by the live
/// client and the own-channel check. Two kinds of bad item are handled differently on purpose:
/// <list type="bullet">
/// <item>A search hit with no video ID, or an upload with no video publish time, is skipped and counted:
/// those are entries Google lists without the facts the record needs (a private or removed upload).</item>
/// <item>A channel or video that Google returned but that lacks a field the record needs fails the whole
/// call as Upstream. Leaving it out would read as "Google omitted it", which counts toward vanishing, and
/// a default (0 views, not made for kids) would store a fact nobody observed. Upstream makes the splitter
/// isolate the one bad video as a failed attempt, which is never a miss.</item>
/// </list>
/// </summary>
internal static class YouTubePublicMappings
{
    public static (IReadOnlyList<SearchHit> Hits, int Skipped) SearchHits(SearchListResponse response)
    {
        var items = response.Items ?? [];
        var hits = items
            .Where(i => !string.IsNullOrEmpty(i.Id?.VideoId) && !string.IsNullOrEmpty(i.Snippet?.ChannelId))
            .Select(i => new SearchHit(i.Id.VideoId, i.Snippet.ChannelId))
            .ToList();
        return (hits, items.Count - hits.Count);
    }

    public static (IReadOnlyList<UploadItem> Items, int Skipped) Uploads(PlaylistItemListResponse response)
    {
        var items = response.Items ?? [];
        var uploads = items
            .Where(i => !string.IsNullOrEmpty(i.ContentDetails?.VideoId)
                && i.ContentDetails.VideoPublishedAtDateTimeOffset is not null)
            .Select(i => new UploadItem(i.ContentDetails.VideoId, i.ContentDetails.VideoPublishedAtDateTimeOffset!.Value))
            .ToList();
        return (uploads, items.Count - uploads.Count);
    }

    public static Result<IReadOnlyList<ChannelFacts>> Channels(ChannelListResponse response) =>
        MapAll(response.Items, c => c.Id, Channel);

    public static Result<IReadOnlyList<VideoStats>> Stats(BatchGetStatsResponse response) =>
        MapAll(response.Items, v => v.Id, Stat);

    public static Result<IReadOnlyList<VideoDetails>> Details(VideoListResponse response) =>
        MapAll(response.Items, v => v.Id, Detail);

    /// <summary>
    /// batchGetStats gives a duration such as "3.5s". Parsed as a decimal in the invariant culture, so no
    /// float error can push a whole number up a second, and rounded UP, so a video just over a length
    /// boundary is never counted under it. Null when the value is missing or not in that form.
    /// </summary>
    public static int? DurationSeconds(object? value)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(text) || !text.EndsWith('s'))
        {
            return null;
        }

        return decimal.TryParse(text[..^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)
            && seconds <= int.MaxValue
            ? (int)decimal.Ceiling(seconds)
            : null;
    }

    private static ChannelFacts? Channel(Channel c) =>
        string.IsNullOrEmpty(c.Id)
        || c.Snippet?.PublishedAtDateTimeOffset is not { } created
        || c.Statistics is not { } stats
        || stats.VideoCount is not { } videos
        || c.ContentDetails?.RelatedPlaylists?.Uploads is not { Length: > 0 } uploads
        || (stats.HiddenSubscriberCount != true && stats.SubscriberCount is null)
            ? null
            : new ChannelFacts(
                c.Id,
                created,
                stats.HiddenSubscriberCount == true ? null : checked((long)stats.SubscriberCount!.Value),
                checked((long)videos),
                uploads);

    private static VideoStats? Stat(VideoStat v) =>
        string.IsNullOrEmpty(v.Id)
        || v.Snippet?.PublishTimeDateTimeOffset is not { } published
        || DurationSeconds(v.ContentDetails?.Duration) is not { } duration
        || v.Statistics?.ViewCount is not { } views
            ? null
            : new VideoStats(v.Id, published, duration, views, v.Statistics.LikeCount, v.Statistics.CommentCount);

    private static VideoDetails? Detail(Video v) =>
        string.IsNullOrEmpty(v.Id)
        || v.Snippet?.Title is not { } title
        || v.Snippet.CategoryId is not { } category
        || v.Status?.MadeForKids is not { } madeForKids
            ? null
            : new VideoDetails(v.Id, title, madeForKids, category);

    // Google wrote this text, so it is shown only when it looks like a YouTube ID.
    private static string ShownId(string? id) =>
        id is { Length: > 0 and <= 64 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? id : "(unreadable id)";

    private static Result<IReadOnlyList<TOut>> MapAll<TIn, TOut>(
        IList<TIn>? items, Func<TIn, string?> idOf, Func<TIn, TOut?> map) where TOut : class
    {
        var mapped = new List<TOut>(items?.Count ?? 0);
        foreach (var item in items ?? [])
        {
            if (map(item) is not { } record)
            {
                return PublicChannelErrorCodes.Failure<IReadOnlyList<TOut>>(PublicChannelErrorCodes.Upstream,
                    $"YouTube returned item '{ShownId(idOf(item))}' without a field the record needs");
            }

            mapped.Add(record);
        }

        return Result<IReadOnlyList<TOut>>.Success(mapped);
    }
}
