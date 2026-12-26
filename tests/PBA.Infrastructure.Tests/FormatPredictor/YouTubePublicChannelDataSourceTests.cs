using System.Net;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The live client must ask Google for exactly what the plan says (date order, the video's own publish time,
// the parts the records need) and turn each answer into the record without inventing a fact. A video
// Google returned but can't be fully read must fail, never look omitted: omission counts toward vanishing.
public class YouTubePublicChannelDataSourceTests
{
    private static readonly DateTimeOffset After = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Search_AsksForNewestVideos_MapsHits_SkipsItemsWithoutVideo()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, """
            {"nextPageToken":"FIXTURE_PAGE_2","items":[
              {"id":{"kind":"youtube#video","videoId":"FIXTURE_V1"},"snippet":{"channelId":"FIXTURE_C1"}},
              {"id":{"kind":"youtube#channel","channelId":"FIXTURE_C9"},"snippet":{"channelId":"FIXTURE_C9"}},
              {"id":{"kind":"youtube#video","videoId":"FIXTURE_V2"},"snippet":{"channelId":"FIXTURE_C2"}}]}
            """));

        var result = await h.Client.SearchVideosAsync(new SearchRequest("ai tools", After, "FIXTURE_PAGE_1"), default);

        Assert.True(result.IsSuccess);
        Assert.Equal([new SearchHit("FIXTURE_V1", "FIXTURE_C1"), new SearchHit("FIXTURE_V2", "FIXTURE_C2")], result.Value!.Hits);
        Assert.Equal("FIXTURE_PAGE_2", result.Value.NextPageToken);
        var q = h.Query();
        Assert.Contains("/youtube/v3/search", Assert.Single(h.Http.Requests).AbsolutePath);
        Assert.Equal(("snippet", "video", "date", "ai tools", "50", "FIXTURE_PAGE_1"),
            (q["part"], q["type"], q["order"], q["q"], q["maxResults"], q["pageToken"]));
        Assert.Equal(After, DateTimeOffset.Parse(q["publishedAfter"]));
        Assert.False(q.ContainsKey("key"));
        Assert.Equal(LiveClientHarness.Key, Assert.Single(h.Http.KeyHeaders));
        Assert.Contains(h.Log.Entries, e => e.Message.Contains("skipped"));
    }

    [Fact]
    public async Task Channels_MapsFacts_HiddenSubscribersAreNull_MissingChannelsLeftOut()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, """
            {"items":[
              {"id":"FIXTURE_C1","snippet":{"publishedAt":"2026-01-02T03:04:05Z"},
               "statistics":{"subscriberCount":"1230","hiddenSubscriberCount":false,"videoCount":"12"},
               "contentDetails":{"relatedPlaylists":{"uploads":"FIXTURE_UU1"}}},
              {"id":"FIXTURE_C2","snippet":{"publishedAt":"2026-05-06T00:00:00Z"},
               "statistics":{"hiddenSubscriberCount":true,"videoCount":"3"},
               "contentDetails":{"relatedPlaylists":{"uploads":"FIXTURE_UU2"}}}]}
            """));

        var result = await h.Client.GetChannelsAsync(["FIXTURE_C1", "FIXTURE_C2", "FIXTURE_GONE"], default);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [
                new ChannelFacts("FIXTURE_C1", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), 1230, 12, "FIXTURE_UU1"),
                new ChannelFacts("FIXTURE_C2", new DateTimeOffset(2026, 5, 6, 0, 0, 0, TimeSpan.Zero), null, 3, "FIXTURE_UU2"),
            ],
            result.Value);
        var q = h.Query();
        Assert.Equal(("snippet,statistics,contentDetails", "FIXTURE_C1,FIXTURE_C2,FIXTURE_GONE"), (q["part"], q["id"]));
    }

    [Theory]
    [InlineData("""{"snippet":{"publishedAt":"2026-01-02T03:04:05Z"},"statistics":{"subscriberCount":"5","videoCount":"1"}}""")]
    [InlineData("""{"statistics":{"subscriberCount":"5","videoCount":"1"},"contentDetails":{"relatedPlaylists":{"uploads":"FIXTURE_UU"}}}""")]
    [InlineData("""{"snippet":{"publishedAt":"2026-01-02T03:04:05Z"},"statistics":{"videoCount":"1"},"contentDetails":{"relatedPlaylists":{"uploads":"FIXTURE_UU"}}}""")]
    public async Task Channels_ReturnedChannelMissingAField_FailsUpstream(string fields)
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK,
            $$"""{"items":[{"id":"FIXTURE_C1",{{fields[1..^1]}}}]}"""));

        var result = await h.Client.GetChannelsAsync(["FIXTURE_C1"], default);

        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(result));
    }

    // A count the record can't hold must fail the call, not throw past the client.
    [Fact]
    public async Task Channels_CountPastLongMax_FailsUpstream()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, """
            {"items":[{"id":"FIXTURE_C1","snippet":{"publishedAt":"2026-01-02T03:04:05Z"},
              "statistics":{"subscriberCount":"18446744073709551615","videoCount":"1"},
              "contentDetails":{"relatedPlaylists":{"uploads":"FIXTURE_UU1"}}}]}
            """));

        var result = await h.Client.GetChannelsAsync(["FIXTURE_C1"], default);

        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(result));
    }

    [Fact]
    public async Task Uploads_UseTheVideosOwnPublishTime_SkipEntriesWithoutOne()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, """
            {"nextPageToken":"FIXTURE_NEXT","items":[
              {"snippet":{"publishedAt":"2026-12-09T00:00:00Z"},
               "contentDetails":{"videoId":"FIXTURE_V1","videoPublishedAt":"2026-12-01T10:00:00Z"}},
              {"contentDetails":{"videoId":"FIXTURE_PRIVATE"}}]}
            """));

        var result = await h.Client.GetUploadsPageAsync("FIXTURE_UU1", null, default);

        Assert.True(result.IsSuccess);
        Assert.Equal([new UploadItem("FIXTURE_V1", new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero))], result.Value!.Items);
        Assert.Equal("FIXTURE_NEXT", result.Value.NextPageToken);
        var q = h.Query();
        Assert.Equal(("contentDetails", "FIXTURE_UU1", "50"), (q["part"], q["playlistId"], q["maxResults"]));
        Assert.False(q.ContainsKey("pageToken"));
    }

    [Fact]
    public async Task Stats_MapCounts_RoundDurationUp_HiddenCountsAreNull()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, """
            {"items":[
              {"id":"FIXTURE_V1","snippet":{"publishTime":"2026-12-01T10:00:00Z"},
               "statistics":{"viewCount":"1500","likeCount":"20","commentCount":"3"},"contentDetails":{"duration":"61.5s"}},
              {"id":"FIXTURE_V2","snippet":{"publishTime":"2026-12-02T10:00:00Z"},
               "statistics":{"viewCount":"7"},"contentDetails":{"duration":"0s"}}]}
            """));

        var result = await h.Client.GetVideoStatsAsync(["FIXTURE_V1", "FIXTURE_V2"], default);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [
                new VideoStats("FIXTURE_V1", new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), 62, 1500, 20, 3),
                new VideoStats("FIXTURE_V2", new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero), 0, 7, null, null),
            ],
            result.Value);
        var q = h.Query();
        Assert.Contains("videos:batchGetStats", Uri.UnescapeDataString(Assert.Single(h.Http.Requests).AbsolutePath));
        Assert.Equal(("id,snippet,statistics,contentDetails", "FIXTURE_V1,FIXTURE_V2"), (q["part"], q["id"]));
    }

    [Theory]
    [InlineData("""{"snippet":{"publishTime":"2026-12-01T10:00:00Z"},"contentDetails":{"duration":"5s"}}""")]
    [InlineData("""{"statistics":{"viewCount":"1"},"contentDetails":{"duration":"5s"}}""")]
    [InlineData("""{"snippet":{"publishTime":"2026-12-01T10:00:00Z"},"statistics":{"viewCount":"1"},"contentDetails":{"duration":"PT5S"}}""")]
    [InlineData("""{"snippet":{"publishTime":"2026-12-01T10:00:00Z"},"statistics":{"viewCount":"1"}}""")]
    public async Task Stats_ReturnedVideoMissingAField_FailsUpstream_NotOmitted(string fields)
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK,
            $$"""{"items":[{"id":"FIXTURE_V1",{{fields[1..^1]}}}]}"""));

        var result = await h.Client.GetVideoStatsAsync(["FIXTURE_V1"], default);

        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(result));
    }

    [Fact]
    public async Task Details_MapTitleFlagAndCategory()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, """
            {"items":[{"id":"FIXTURE_V1","snippet":{"title":"A title","categoryId":"28"},"status":{"madeForKids":true}}]}
            """));

        var result = await h.Client.GetVideoDetailsAsync(["FIXTURE_V1"], default);

        Assert.Equal([new VideoDetails("FIXTURE_V1", "A title", true, "28")], result.Value);
        var q = h.Query();
        Assert.Equal(("snippet,status", "FIXTURE_V1"), (q["part"], q["id"]));
    }

    // A missing made-for-kids flag must not become "not for kids": that would let a kids video into the study.
    [Fact]
    public async Task Details_WithoutMadeForKids_FailsUpstream()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, """
            {"items":[{"id":"FIXTURE_V1","snippet":{"title":"A title","categoryId":"28"},"status":{}}]}
            """));

        var result = await h.Client.GetVideoDetailsAsync(["FIXTURE_V1"], default);

        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(result));
    }

    [Fact]
    public async Task Batches_EmptyIsAnsweredWithoutARequest_OverFiftyIsRefused()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Forbidden());
        var tooMany = Enumerable.Range(0, 51).Select(i => $"FIXTURE_V{i}").ToList();

        Assert.Empty((await h.Client.GetChannelsAsync([], default)).Value!);
        Assert.Empty((await h.Client.GetVideoStatsAsync([], default)).Value!);
        Assert.Empty((await h.Client.GetVideoDetailsAsync([], default)).Value!);
        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(await h.Client.GetChannelsAsync(tooMany, default)));
        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(await h.Client.GetVideoStatsAsync(tooMany, default)));
        Assert.Equal(PublicChannelErrorCodes.Upstream, PublicChannelErrorCodes.CodeOf(await h.Client.GetVideoDetailsAsync(tooMany, default)));
        Assert.Empty(h.Http.Requests);
    }

    [Fact]
    public async Task Batches_FiftyIds_GoInOneGet()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, """{"items":[]}"""));
        var fifty = Enumerable.Range(0, 50).Select(i => $"FIXTURE_VIDEO_{i:D3}").ToList();

        var result = await h.Client.GetVideoStatsAsync(fifty, default);

        Assert.True(result.IsSuccess);
        Assert.Equal(50, h.Query()["id"].Split(',').Length);
    }

    [Theory]
    [InlineData("0s", 0)]
    [InlineData("3s", 3)]
    [InlineData("3.5s", 4)]
    [InlineData("3.000000001s", 4)]
    [InlineData("59.999999999s", 60)]
    [InlineData("60.000000000s", 60)]
    public void Duration_ParsedInvariantly_RoundedUp(string value, int expected) =>
        Assert.Equal(expected, YouTubePublicMappings.DurationSeconds(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("3")]
    [InlineData("PT3S")]
    [InlineData("-1s")]
    [InlineData("3,5s")]
    public void Duration_NotInTheExpectedForm_IsNull(string? value) =>
        Assert.Null(YouTubePublicMappings.DurationSeconds(value));
}
