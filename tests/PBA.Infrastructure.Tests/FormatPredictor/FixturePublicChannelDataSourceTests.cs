using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Publishing;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The fixture source must behave like the YouTube Data API where the collector depends on it:
// date order, paging, the 50-id cap and channels that silently disappear.
public class FixturePublicChannelDataSourceTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

    private static SyntheticChannel Channel(int index, IReadOnlyList<SyntheticVideo> uploads,
        IReadOnlyList<string>? queries = null, DateTimeOffset? vanishedAt = null, long? subscribers = 100) =>
        new($"FIXTURE_UC{index}", $"FIXTURE_UU{index}", Now.AddDays(-200), subscribers,
            queries ?? ["q"], vanishedAt, uploads);

    private static IReadOnlyList<SyntheticVideo> Uploads(int channel, int count, double daysApart, int futureCount = 0) =>
        Enumerable.Range(0, count)
            .Select(i => new SyntheticVideo($"FIXTURE_v{channel}_{i:D4}", Now.AddDays(-i * daysApart), 1000 + i))
            .Concat(Enumerable.Range(1, futureCount)
                .Select(i => new SyntheticVideo($"FIXTURE_v{channel}_f{i}", Now.AddDays(i), 0)))
            .ToList();

    private static FixturePublicChannelDataSource Source(SyntheticWorld world, DateTimeOffset? now = null) =>
        new(world, new FixedClock(now ?? Now));

    [Fact]
    public async Task FixtureSource_SearchHonoursPublishedAfterAndDateOrder()
    {
        var world = SyntheticWorld.FromChannels(
        [
            Channel(1, Uploads(1, 80, 1.0, futureCount: 2)),
            Channel(2, Uploads(2, 40, 1.5)),
            Channel(3, Uploads(3, 20, 1.0), queries: ["other"]),
        ]);
        var source = Source(world);
        var publishedAfter = Now.AddDays(-30);

        var hits = new List<SearchHit>();
        string? token = null;
        var pages = 0;
        do
        {
            var page = await source.SearchVideosAsync(new SearchRequest("Q", publishedAfter, token), CancellationToken.None);
            Assert.True(page.IsSuccess);
            hits.AddRange(page.Value!.Hits);
            token = page.Value.NextPageToken;
            pages++;
        } while (token is not null);

        Assert.Equal(2, pages);
        var published = world.Channels.SelectMany(c => c.Uploads).ToDictionary(v => v.VideoId, v => v.PublishedAt);
        Assert.All(hits, h => Assert.InRange(published[h.VideoId], publishedAfter, Now));
        for (var i = 1; i < hits.Count; i++)
        {
            var (prev, cur) = (hits[i - 1], hits[i]);
            Assert.True(published[prev.VideoId] > published[cur.VideoId]
                || (published[prev.VideoId] == published[cur.VideoId]
                    && string.CompareOrdinal(prev.VideoId, cur.VideoId) < 0));
        }

        var expected = world.Channels.Where(c => c.Queries.Contains("q"))
            .SelectMany(c => c.Uploads.Select(v => (v.VideoId, c.ChannelId, v.PublishedAt)))
            .Where(v => v.PublishedAt >= publishedAfter && v.PublishedAt <= Now)
            .Select(v => new SearchHit(v.VideoId, v.ChannelId))
            .OrderBy(h => h.VideoId, StringComparer.Ordinal).ToList();
        Assert.Equal(52, expected.Count);
        Assert.Equal(expected, hits.OrderBy(h => h.VideoId, StringComparer.Ordinal));

        var none = await source.SearchVideosAsync(new SearchRequest("nobody", publishedAfter, null), CancellationToken.None);
        Assert.True(none.IsSuccess);
        Assert.Empty(none.Value!.Hits);
        Assert.Null(none.Value.NextPageToken);
    }

    [Fact]
    public async Task FixtureSource_GetChannels_MoreThan50Ids_Fails()
    {
        var world = SyntheticWorld.FromChannels([Channel(1, Uploads(1, 3, 1.0))]);
        var source = Source(world);
        var fiftyOne = Enumerable.Range(0, 51).Select(i => $"FIXTURE_UC{i}").ToList();

        var tooMany = await source.GetChannelsAsync(fiftyOne, CancellationToken.None);
        var fifty = await source.GetChannelsAsync(fiftyOne.Take(50).ToList(), CancellationToken.None);

        Assert.False(tooMany.IsSuccess);
        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(tooMany));
        Assert.True(fifty.IsSuccess);
        Assert.Single(fifty.Value!);
    }

    [Fact]
    public async Task FixtureSource_VanishedChannel_OmittedFromGetChannels()
    {
        var laterVanish = Now.AddDays(3);
        var world = SyntheticWorld.FromChannels(
        [
            Channel(1, Uploads(1, 4, 1.0, futureCount: 1)),
            Channel(2, Uploads(2, 4, 1.0), vanishedAt: Now.AddDays(-1)),
            Channel(3, Uploads(3, 6, 2.0), vanishedAt: laterVanish, subscribers: null),
        ]);
        string[] ids = ["FIXTURE_UC3", "FIXTURE_UC2", "FIXTURE_UCunknown", "FIXTURE_UC1", "FIXTURE_UC3"];

        var result = await Source(world).GetChannelsAsync(ids, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(
        [
            new ChannelFacts("FIXTURE_UC3", Now.AddDays(-200), null, 6, "FIXTURE_UU3"),
            new ChannelFacts("FIXTURE_UC1", Now.AddDays(-200), 100, 4, "FIXTURE_UU1"),
        ], result.Value!);

        var vanishedUploads = await Source(world).GetUploadsPageAsync("FIXTURE_UU2", null, CancellationToken.None);
        Assert.Equal(PublicChannelErrorCodes.NotFound, PublicChannelErrorCodes.CodeOf(vanishedUploads));

        var later = await Source(world, laterVanish.AddMinutes(1)).GetChannelsAsync(ids, CancellationToken.None);
        Assert.Equal(["FIXTURE_UC1"], later.Value!.Select(c => c.ChannelId));
    }

    [Fact]
    public async Task FixtureSource_UploadsPages_NewestFirst_EndWithNullToken()
    {
        var world = SyntheticWorld.FromChannels([Channel(1, Uploads(1, 120, 0.5, futureCount: 3))]);
        var source = Source(world);

        var sizes = new List<int>();
        var items = new List<UploadItem>();
        string? token = null;
        do
        {
            var page = await source.GetUploadsPageAsync("FIXTURE_UU1", token, CancellationToken.None);
            Assert.True(page.IsSuccess);
            sizes.Add(page.Value!.Items.Count);
            items.AddRange(page.Value.Items);
            token = page.Value.NextPageToken;
        } while (token is not null);

        Assert.Equal([50, 50, 20], sizes);
        Assert.All(items, i => Assert.True(i.VideoPublishedAt <= Now));
        var published = world.Channels[0].Uploads.ToDictionary(v => v.VideoId, v => v.PublishedAt);
        Assert.All(items, i => Assert.Equal(published[i.VideoId], i.VideoPublishedAt));
        Assert.Equal(items.OrderByDescending(i => i.VideoPublishedAt).ToList(), items);
        var facts = await source.GetChannelsAsync(["FIXTURE_UC1"], CancellationToken.None);
        Assert.Equal(items.Count, facts.Value!.Single().VideoCount);

        var unknown = await source.GetUploadsPageAsync("FIXTURE_UUnone", null, CancellationToken.None);
        Assert.Equal(PublicChannelErrorCodes.NotFound, PublicChannelErrorCodes.CodeOf(unknown));
        var badToken = await source.GetUploadsPageAsync("FIXTURE_UU1", "garbage", CancellationToken.None);
        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(badToken));
    }

    [Fact]
    public void ErrorCodes_UnknownCode_Throws()
    {
        Assert.Throws<ArgumentException>(() => PublicChannelErrorCodes.Failure<int>("Typo"));
        var failure = PublicChannelErrorCodes.Failure<int>(PublicChannelErrorCodes.RateLimited, "slow down");
        Assert.Equal(PublicChannelErrorCodes.RateLimited, PublicChannelErrorCodes.CodeOf(failure));
        Assert.Equal("slow down", failure.Errors[1]);
        Assert.Null(PublicChannelErrorCodes.CodeOf(PBA.Domain.Common.Result<int>.Success(1)));
    }
}
