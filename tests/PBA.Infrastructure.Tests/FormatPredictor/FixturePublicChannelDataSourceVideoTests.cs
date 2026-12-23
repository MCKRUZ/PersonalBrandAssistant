using System.Collections.Frozen;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The fixture's video answers must reproduce every shape tracking has to survive: partial batches, the
// two unverified all-omitted shapes, stats-only and both-call omissions, and one bad id failing a batch.
public class FixturePublicChannelDataSourceVideoTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

    private static SyntheticVideo Video(string id, double daysAgo = 3, long views = 9_000) =>
        new(id, Now.AddDays(-daysAgo), views);

    private static SyntheticChannel Channel(int index, IReadOnlyList<SyntheticVideo> uploads, DateTimeOffset? vanishedAt = null) =>
        new($"FIXTURE_UC{index}", $"FIXTURE_UU{index}", Now.AddDays(-200), 100, ["q"], vanishedAt, uploads);

    private static SyntheticWorld World(params SyntheticVideo[] uploads) => SyntheticWorld.FromChannels([Channel(1, uploads)]);

    private static FixturePublicChannelDataSource Source(SyntheticWorld world, FixtureSourceBehaviour? behaviour = null) =>
        new(world, new TestClock(Now), behaviour);

    private static IReadOnlySet<string> Ids(params string[] ids) => ids.ToFrozenSet(StringComparer.Ordinal);

    [Fact]
    public async Task GetVideoStats_ReturnsCurveViewsAndTruePublishTime()
    {
        var video = Video("FIXTURE_vA") with { GrowthTauDays = 2, DurationSeconds = 95, ListedPublishSkew = TimeSpan.FromHours(-1) };

        var result = await Source(World(video)).GetVideoStatsAsync(["FIXTURE_vA"], default);

        var views = video.ViewsAt(Now);
        Assert.InRange(views, 1, video.Views - 1);
        Assert.Equal(new VideoStats("FIXTURE_vA", video.PublishedAt, 95, views, views / 20, views / 100),
            Assert.Single(result.Value!));
    }

    [Fact]
    public async Task GetVideoStats_MadeForKids_CommentsNull()
    {
        var video = Video("FIXTURE_vK") with { MadeForKids = true };

        var stats = Assert.Single((await Source(World(video)).GetVideoStatsAsync(["FIXTURE_vK"], default)).Value!);

        Assert.Null(stats.Comments);
        Assert.Equal(stats.Views / 20, stats.Likes);
    }

    [Fact]
    public async Task GetVideoStats_OmitsUnknownFutureVanishedAndVanishedChannel()
    {
        var world = SyntheticWorld.FromChannels(
        [
            Channel(1,
            [
                Video("FIXTURE_vLive"),
                new SyntheticVideo("FIXTURE_vFuture", Now.AddSeconds(1), 10),
                Video("FIXTURE_vGoneNow") with { VanishedAt = Now },
                Video("FIXTURE_vGoingSoon") with { VanishedAt = Now.AddSeconds(1) },
            ]),
            Channel(2, [Video("FIXTURE_vOrphan")], vanishedAt: Now.AddDays(-1)),
        ]);
        string[] ids =
        [
            "FIXTURE_vLive", "FIXTURE_vUnknown", "FIXTURE_vFuture", "FIXTURE_vGoneNow",
            "FIXTURE_vGoingSoon", "FIXTURE_vOrphan", "FIXTURE_vLive",
        ];

        var result = await Source(world).GetVideoStatsAsync(ids, default);

        Assert.True(result.IsSuccess);
        Assert.Equal(["FIXTURE_vLive", "FIXTURE_vGoingSoon"], result.Value!.Select(s => s.VideoId));
    }

    [Fact]
    public async Task GetVideoDetails_ReturnsTitleFlagsCategory_AndStatsWithheldVideo()
    {
        var x = Video("FIXTURE_vX") with { Title = "Ten castles", MadeForKids = true, CategoryId = "20" };
        var y = Video("FIXTURE_vY", daysAgo: 1);
        var source = Source(World(x, y), new FixtureSourceBehaviour { StatsWithheldVideoIds = Ids("FIXTURE_vX") });

        var stats = await source.GetVideoStatsAsync(["FIXTURE_vX", "FIXTURE_vY"], default);
        var details = await source.GetVideoDetailsAsync(["FIXTURE_vX", "FIXTURE_vY"], default);
        var page = await source.GetUploadsPageAsync("FIXTURE_UU1", null, default);

        Assert.Equal(["FIXTURE_vY"], stats.Value!.Select(s => s.VideoId));
        Assert.Equal(
        [
            new VideoDetails("FIXTURE_vX", "Ten castles", true, "20"),
            new VideoDetails("FIXTURE_vY", "Synthetic video FIXTURE_vY", false, "22"),
        ], details.Value!);
        Assert.Contains(page.Value!.Items, i => i.VideoId == "FIXTURE_vX");
    }

    [Fact]
    public async Task GetVideo_DetailsWithheld_OmittedFromDetailsOnly()
    {
        var source = Source(World(Video("FIXTURE_vA"), Video("FIXTURE_vB")),
            new FixtureSourceBehaviour { DetailsWithheldVideoIds = Ids("FIXTURE_vA") });

        var stats = await source.GetVideoStatsAsync(["FIXTURE_vA", "FIXTURE_vB"], default);
        var details = await source.GetVideoDetailsAsync(["FIXTURE_vA", "FIXTURE_vB"], default);

        Assert.Equal(["FIXTURE_vA", "FIXTURE_vB"], stats.Value!.Select(s => s.VideoId));
        Assert.Equal(["FIXTURE_vB"], details.Value!.Select(d => d.VideoId));
    }

    [Theory]
    [InlineData("stats", AllOmittedBatchMode.EmptyList)]
    [InlineData("stats", AllOmittedBatchMode.NotFound)]
    [InlineData("details", AllOmittedBatchMode.EmptyList)]
    [InlineData("details", AllOmittedBatchMode.NotFound)]
    public async Task GetVideo_AllOmittedBatch_ModeDecidesShape(string method, AllOmittedBatchMode mode)
    {
        var world = World(Video("FIXTURE_vLive"), Video("FIXTURE_vGone") with { VanishedAt = Now.AddDays(-1) },
            Video("FIXTURE_vGone2") with { VanishedAt = Now.AddHours(-1) });
        var source = Source(world, new FixtureSourceBehaviour { AllOmittedBatch = mode });

        var allOmitted = await CallAsync(source, method, ["FIXTURE_vGone", "FIXTURE_vGone2", "FIXTURE_vUnknown"]);
        var onePresent = await CallAsync(source, method, ["FIXTURE_vGone", "FIXTURE_vLive"]);
        var nothingAsked = await CallAsync(source, method, []);

        var expected = mode == AllOmittedBatchMode.EmptyList ? (true, (string?)null) : (false, PublicChannelErrorCodes.NotFound);
        Assert.Equal(expected, (allOmitted.Ok, allOmitted.Code));
        Assert.Empty(allOmitted.Ids);
        Assert.True(onePresent.Ok);
        Assert.Equal(["FIXTURE_vLive"], onePresent.Ids);
        Assert.True(nothingAsked.Ok);
    }

    [Theory]
    [InlineData("stats")]
    [InlineData("details")]
    public async Task GetVideo_MoreThan50Ids_Upstream_Exactly50Allowed(string method)
    {
        var source = Source(World(Video("FIXTURE_v0")));
        var ids = Enumerable.Range(0, 51).Select(i => $"FIXTURE_v{i}").ToList();

        var tooMany = await CallAsync(source, method, ids);
        var fifty = await CallAsync(source, method, ids.Take(50).ToList());

        Assert.Equal((false, PublicChannelErrorCodes.Upstream), (tooMany.Ok, tooMany.Code));
        Assert.True(fifty.Ok);
        Assert.Equal(["FIXTURE_v0"], fifty.Ids);
    }

    [Theory]
    [InlineData("stats")]
    [InlineData("details")]
    public async Task GetVideo_BatchContainsFailingId_Upstream_OthersSucceed(string method)
    {
        var source = Source(World(Video("FIXTURE_vA"), Video("FIXTURE_vB"), Video("FIXTURE_vC")),
            new FixtureSourceBehaviour { FailingVideoIds = Ids("FIXTURE_vB") });

        var batch = await CallAsync(source, method, ["FIXTURE_vA", "FIXTURE_vB", "FIXTURE_vC"]);
        var a = await CallAsync(source, method, ["FIXTURE_vA"]);
        var c = await CallAsync(source, method, ["FIXTURE_vC"]);

        Assert.Equal((false, PublicChannelErrorCodes.Upstream), (batch.Ok, batch.Code));
        Assert.Equal(["FIXTURE_vA"], a.Ids);
        Assert.Equal(["FIXTURE_vC"], c.Ids);
    }

    private static async Task<(bool Ok, string? Code, IReadOnlyList<string> Ids)> CallAsync(
        FixturePublicChannelDataSource source, string method, IReadOnlyList<string> ids)
    {
        if (method == "stats")
        {
            var stats = await source.GetVideoStatsAsync(ids, default);
            return (stats.IsSuccess, PublicChannelErrorCodes.CodeOf(stats),
                stats.IsSuccess ? stats.Value!.Select(s => s.VideoId).ToList() : []);
        }

        var details = await source.GetVideoDetailsAsync(ids, default);
        return (details.IsSuccess, PublicChannelErrorCodes.CodeOf(details),
            details.IsSuccess ? details.Value!.Select(d => d.VideoId).ToList() : []);
    }
}
