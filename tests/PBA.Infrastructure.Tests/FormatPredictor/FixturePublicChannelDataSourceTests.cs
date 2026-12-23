using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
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

    // A vanished video must leave every answer, or tracking would see it reappear on every uploads page.
    [Fact]
    public async Task GetUploadsPage_VanishedVideo_NotListed_VideoCountAndSearchExcludeIt()
    {
        var gone = new SyntheticVideo("FIXTURE_v1_gone", Now.AddDays(-3), 500) { VanishedAt = Now.AddDays(-1) };
        var kept = new SyntheticVideo("FIXTURE_v1_kept", Now.AddDays(-2), 500);
        var world = SyntheticWorld.FromChannels([Channel(1, [gone, kept])]);
        var source = Source(world);
        var search = new SearchRequest("q", Now.AddDays(-30), null);

        var page = await source.GetUploadsPageAsync("FIXTURE_UU1", null, default);
        var facts = await source.GetChannelsAsync(["FIXTURE_UC1"], default);
        var hits = await source.SearchVideosAsync(search, default);
        var beforeVanish = await Source(world, Now.AddDays(-1).AddSeconds(-1)).GetUploadsPageAsync("FIXTURE_UU1", null, default);

        Assert.Equal(["FIXTURE_v1_kept"], page.Value!.Items.Select(i => i.VideoId));
        Assert.Equal(1, facts.Value!.Single().VideoCount);
        Assert.Equal(["FIXTURE_v1_kept"], hits.Value!.Hits.Select(h => h.VideoId));
        Assert.Equal(["FIXTURE_v1_kept", "FIXTURE_v1_gone"], beforeVanish.Value!.Items.Select(i => i.VideoId));
    }

    [Fact]
    public async Task GetUploadsPage_ListedPublishSkew_ReportsSkewedTime()
    {
        var skewed = new SyntheticVideo("FIXTURE_v1_skew", Now.AddHours(2), 500) { ListedPublishSkew = TimeSpan.FromHours(-1) };
        var reordered = new SyntheticVideo("FIXTURE_v1_late", Now.AddDays(-2), 500) { ListedPublishSkew = TimeSpan.FromDays(2) };
        var plain = new SyntheticVideo("FIXTURE_v1_plain", Now.AddDays(-1), 500);
        var world = SyntheticWorld.FromChannels([Channel(1, [skewed, reordered, plain])]);

        var before = await Source(world, Now.AddHours(2).AddSeconds(-1)).GetUploadsPageAsync("FIXTURE_UU1", null, default);
        var at = await Source(world, Now.AddHours(2)).GetUploadsPageAsync("FIXTURE_UU1", null, default);

        Assert.DoesNotContain(before.Value!.Items, i => i.VideoId == skewed.VideoId);
        Assert.Equal(
        [
            new UploadItem("FIXTURE_v1_skew", Now.AddHours(1)),
            new UploadItem("FIXTURE_v1_late", Now),
            new UploadItem("FIXTURE_v1_plain", Now.AddDays(-1)),
        ], at.Value!.Items);
    }

    [Fact]
    public async Task GetUploadsPage_HorizonWorld_UploadsAppearAsClockAdvances()
    {
        var world = SyntheticWorld.Generate(new SyntheticWorldSpec
        {
            Seed = 42, Anchor = Now, Queries = ["q"], ChannelCount = 400, UploadHorizonDays = 30,
        });
        var channel = world.Channels.First(c => c.Uploads.Count < FixturePublicChannelDataSource.PageSize
            && c.Uploads.Any(v => v.PublishedAt > Now) && (c.VanishedAt is null || c.VanishedAt > Now.AddDays(30)));

        var early = await Source(world, Now).GetUploadsPageAsync(channel.UploadsPlaylistId, null, default);
        var late = await Source(world, Now.AddDays(30)).GetUploadsPageAsync(channel.UploadsPlaylistId, null, default);

        Assert.True(late.Value!.Items.Count > early.Value!.Items.Count,
            $"{channel.ChannelId}: {early.Value.Items.Count} then {late.Value.Items.Count}");
    }

    // Pin: slice 3 changes how the fixture filters and sorts, so every slice 2 answer must stay byte-identical.
    [Fact]
    public async Task FixtureSource_Slice2Answers_Unchanged()
    {
        const string Pinned = "094214CEA12E8C41E78EBAF1F55468AD4AEA058A9CD65A1F1EF5F4F55DDAD5E3";
        var world = SyntheticWorld.Generate(new SyntheticWorldSpec
        {
            Seed = 42,
            Anchor = Now,
            Queries = ["faceless history", "ai news recap", "minecraft builds"],
            ChannelCount = 400,
        });

        var text = new StringBuilder();
        foreach (var at in new[] { Now, Now.AddDays(10) })
        {
            var source = new FixturePublicChannelDataSource(world, new TestClock(at));
            await AppendChannelsAsync(text, world, source);
            foreach (var channel in world.Channels)
            {
                await AppendPagesAsync(text, t => source.GetUploadsPageAsync(channel.UploadsPlaylistId, t, default),
                    p => p.Items.Select(i => $"{i.VideoId}@{i.VideoPublishedAt:O}"), p => p.NextPageToken);
            }

            foreach (var query in world.Channels.SelectMany(c => c.Queries).Distinct().Order(StringComparer.Ordinal))
            {
                await AppendPagesAsync(text,
                    t => source.SearchVideosAsync(new SearchRequest(query, DateTimeOffset.MinValue, t), default),
                    p => p.Hits.Select(h => $"{h.VideoId}/{h.ChannelId}"), p => p.NextPageToken);
            }
        }

        Assert.Equal(Pinned, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))));
    }

    private static async Task AppendChannelsAsync(StringBuilder text, SyntheticWorld world, FixturePublicChannelDataSource source)
    {
        foreach (var batch in world.Channels.Select(c => c.ChannelId).Chunk(50))
        {
            var facts = await source.GetChannelsAsync(batch, default);
            text.Append(string.Join(";", facts.Value!.Select(f => string.Create(CultureInfo.InvariantCulture,
                $"{f.ChannelId}|{f.AccountCreatedAt:O}|{f.Subscribers}|{f.VideoCount}|{f.UploadsPlaylistId}")))).Append('\n');
        }
    }

    private static async Task AppendPagesAsync<TPage>(StringBuilder text, Func<string?, Task<Result<TPage>>> fetch,
        Func<TPage, IEnumerable<string>> items, Func<TPage, string?> next)
    {
        string? token = null;
        do
        {
            var page = await fetch(token);
            if (!page.IsSuccess)
            {
                text.Append($"ERR:{PublicChannelErrorCodes.CodeOf(page)}").Append('\n');
                return;
            }

            text.Append($"{string.Join(",", items(page.Value!))}#{next(page.Value!)}").Append('\n');
            token = next(page.Value!);
        } while (token is not null);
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
