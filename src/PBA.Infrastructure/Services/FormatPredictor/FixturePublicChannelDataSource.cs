using System.Globalization;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Answers the public-data seam from a <see cref="SyntheticWorld"/>, behaving like the YouTube Data API
/// where the collector depends on it: date order, 50-item pages, at most 50 channel ids, and unknown or
/// vanished channels silently left out. It never reads views and never simulates quota errors.
/// </summary>
public sealed class FixturePublicChannelDataSource(SyntheticWorld world, TimeProvider timeProvider)
    : IPublicChannelDataSource
{
    /// <summary>YouTube's maxResults for search and playlistItems.</summary>
    public const int PageSize = 50;

    /// <summary>The channels.list id limit.</summary>
    public const int MaxChannelIds = 50;

    private const string PageTokenPrefix = "FIXTURE_PAGE_";

    public DataSource Source => DataSource.Fixture;

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = timeProvider.GetUtcNow();
        var hits = world.Channels
            .Where(c => Exists(c, now) && c.Queries.Contains(request.Query, StringComparer.OrdinalIgnoreCase))
            .SelectMany(c => c.Uploads
                .Where(v => v.PublishedAt >= request.PublishedAfter && v.PublishedAt <= now)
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
                c.Uploads.Count(v => v.PublishedAt <= now), c.UploadsPlaylistId))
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

        var items = channel.Uploads
            .Where(v => v.PublishedAt <= now)
            .OrderByDescending(v => v.PublishedAt)
            .ThenBy(v => v.VideoId, StringComparer.Ordinal)
            .Select(v => new UploadItem(v.VideoId, v.PublishedAt))
            .ToList();
        return Task.FromResult(Page(items, pageToken, (page, next) => new UploadsPage(page, next)));
    }

    private static bool Exists(SyntheticChannel channel, DateTimeOffset now) =>
        channel.AccountCreatedAt <= now && (channel.VanishedAt is null || channel.VanishedAt > now);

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
