using System.Globalization;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Answers the public-data seam from a <see cref="SyntheticWorld"/>, behaving like the YouTube Data API
/// where the collector depends on it: date order, 50-item pages, at most 50 ids per batch, and unknown or
/// vanished channels and videos silently left out. It reads a video's views only to answer
/// <see cref="GetVideoStatsAsync"/>, and it never simulates quota errors. <see cref="FixtureSourceBehaviour"/>
/// stages the video-answer shapes that are not world traits.
/// </summary>
public sealed class FixturePublicChannelDataSource(
    SyntheticWorld world, TimeProvider timeProvider, FixtureSourceBehaviour? behaviour = null)
    : IPublicChannelDataSource
{
    /// <summary>YouTube's maxResults for search and playlistItems.</summary>
    public const int PageSize = 50;

    /// <summary>The channels.list id limit.</summary>
    public const int MaxChannelIds = 50;

    /// <summary>The videos.batchGetStats and videos.list id limit.</summary>
    public const int MaxVideoIds = 50;

    private const string PageTokenPrefix = "FIXTURE_PAGE_";

    private readonly FixtureSourceBehaviour _behaviour = behaviour ?? FixtureSourceBehaviour.Default;

    public DataSource Source => DataSource.Fixture;

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = timeProvider.GetUtcNow();
        var hits = world.Channels
            .Where(c => Exists(c, now) && c.Queries.Contains(request.Query, StringComparer.OrdinalIgnoreCase))
            .SelectMany(c => c.Uploads
                .Where(v => v.PublishedAt >= request.PublishedAfter && IsPublic(c, v, now))
                .Select(v => (Hit: new SearchHit(v.VideoId, c.ChannelId), v.PublishedAt)))
            .OrderByDescending(h => h.PublishedAt)
            .ThenBy(h => h.Hit.VideoId, StringComparer.Ordinal)
            .Select(h => h.Hit)
            .ToList();

        return Task.FromResult(Page(hits, request.PageToken, (items, next) => new SearchPage(items, next)));
    }

    public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ids.Count > MaxChannelIds)
        {
            return Task.FromResult(PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(
                PublicChannelErrorCodes.Upstream, $"channels.list accepts at most {MaxChannelIds} ids"));
        }

        var now = timeProvider.GetUtcNow();
        IReadOnlyList<ChannelFacts> facts = ids
            .Distinct(StringComparer.Ordinal)
            .Select(world.FindChannel)
            .Where(c => c is not null && Exists(c, now))
            .Select(c => new ChannelFacts(c!.ChannelId, c.AccountCreatedAt, c.Subscribers,
                c.Uploads.Count(v => IsPublic(c, v, now)), c.UploadsPlaylistId))
            .ToList();
        return Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success(facts));
    }

    public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = timeProvider.GetUtcNow();
        var channel = world.FindByUploadsPlaylist(uploadsPlaylistId);
        if (channel is null || !Exists(channel, now))
        {
            return Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(
                PublicChannelErrorCodes.NotFound, $"playlist {uploadsPlaylistId} not found"));
        }

        // Visibility uses the true publish time; the page reports the listed (possibly skewed) one.
        var items = channel.Uploads
            .Where(v => IsPublic(channel, v, now))
            .Select(v => new UploadItem(v.VideoId, v.PublishedAt + v.ListedPublishSkew))
            .OrderByDescending(i => i.VideoPublishedAt)
            .ThenBy(i => i.VideoId, StringComparer.Ordinal)
            .ToList();
        if (items.Count == 0 && _behaviour.EmptyUploadsListNotFound)
        {
            return Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(
                PublicChannelErrorCodes.NotFound, $"playlist {uploadsPlaylistId} not found"));
        }

        return Task.FromResult(Page(items, pageToken, (page, next) => new UploadsPage(page, next)));
    }

    public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        Task.FromResult(AnswerVideos(ids, _behaviour.StatsWithheldVideoIds, "videos.batchGetStats", (v, now) =>
        {
            var views = v.ViewsAt(now);
            return new VideoStats(v.VideoId, v.PublishedAt, v.DurationSeconds, views, views / 20,
                v.MadeForKids ? null : views / 100);
        }, ct));

    public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        Task.FromResult(AnswerVideos(ids, _behaviour.DetailsWithheldVideoIds, "videos.list",
            (v, _) => new VideoDetails(v.VideoId, v.Title, v.MadeForKids, v.CategoryId), ct));

    // Distinct ids in request order; callers must key results by VideoId, since the live API promises no order.
    private Result<IReadOnlyList<T>> AnswerVideos<T>(IReadOnlyList<string> ids, IReadOnlySet<string> withheld,
        string method, Func<SyntheticVideo, DateTimeOffset, T> project, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ids.Count > MaxVideoIds)
        {
            return PublicChannelErrorCodes.Failure<IReadOnlyList<T>>(
                PublicChannelErrorCodes.Upstream, $"{method} accepts at most {MaxVideoIds} ids");
        }

        if (ids.Any(_behaviour.FailingVideoIds.Contains))
        {
            return PublicChannelErrorCodes.Failure<IReadOnlyList<T>>(PublicChannelErrorCodes.Upstream, "scripted fixture failure");
        }

        var now = timeProvider.GetUtcNow();
        IReadOnlyList<T> kept = ids
            .Distinct(StringComparer.Ordinal)
            .Where(id => !withheld.Contains(id))
            .Select(world.FindVideo)
            .Where(found => found is { } f && IsPublic(f.Channel, f.Video, now))
            .Select(found => project(found!.Value.Video, now))
            .ToList();

        return kept.Count == 0 && ids.Count > 0 && _behaviour.AllOmittedBatch == AllOmittedBatchMode.NotFound
            ? PublicChannelErrorCodes.Failure<IReadOnlyList<T>>(PublicChannelErrorCodes.NotFound, "every requested id was omitted")
            : Result<IReadOnlyList<T>>.Success(kept);
    }

    private static bool Exists(SyntheticChannel channel, DateTimeOffset now) =>
        channel.AccountCreatedAt <= now && (channel.VanishedAt is null || channel.VanishedAt > now);

    private static bool IsPublic(SyntheticChannel channel, SyntheticVideo video, DateTimeOffset now) =>
        Exists(channel, now) && video.IsPublicAt(now);

    // Tokens are opaque offsets; one that does not parse or is out of range is a bad request, as at Google.
    private static Result<TPage> Page<TItem, TPage>(
        IReadOnlyList<TItem> all, string? token, Func<IReadOnlyList<TItem>, string?, TPage> build)
    {
        var offset = 0;
        if (token is not null
            && (!token.StartsWith(PageTokenPrefix, StringComparison.Ordinal)
                || !int.TryParse(token.AsSpan(PageTokenPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out offset)
                || offset <= 0 || offset >= all.Count))
        {
            return PublicChannelErrorCodes.Failure<TPage>(PublicChannelErrorCodes.Upstream, "invalid page token");
        }

        var next = offset + PageSize < all.Count
            ? string.Create(CultureInfo.InvariantCulture, $"{PageTokenPrefix}{offset + PageSize}")
            : null;
        return Result<TPage>.Success(build(all.Skip(offset).Take(PageSize).ToList(), next));
    }
}
