using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.ChannelAnalytics;
using PBA.Application.Features.ChannelAnalytics.Queries;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.Features.ChannelAnalytics;

// Slice 8 plan, section 6: the Short-guess check compares the study's "at most 180 seconds is likely a Short" guess
// with YouTube's own content type on the owner's connected channel. A wrong count here would tell the owner the
// Shorts split can be trusted when it can't, so each kind of video is planted once and its cell checked.
public class GetShortGuessCheckTests
{
    private const string Token = "fresh-token";

    // (video, YouTube's type, length in seconds). Null length: videos.list gave none.
    private static readonly (string Id, string Type, int? Seconds)[] Reported =
    [
        ("short-ok", "SHORTS", 30), ("short-ok-2", "SHORTS", 180), ("long-ok", "VIDEO_ON_DEMAND", 600),
        ("long-guessed-short", "VIDEO_ON_DEMAND", 120), ("short-guessed-long", "SHORTS", 200),
        ("live", "LIVE_STREAM", 90), ("story", "STORY", 15), ("odd", "UNSPECIFIED", 40), ("no-length", "SHORTS", null),
    ];

    private static readonly string[] Uploads = [.. Reported.Select(r => r.Id), "no-analytics-row"];

    private sealed class World
    {
        public Mock<IYouTubeApiClient> YouTube { get; } = new();
        public Mock<IPlatformTokenProvider> Tokens { get; } = new();
        public List<YouTubeReportRequest> Reports { get; } = [];
        public ShortGuessCheckCache Cache { get; } = new();
        public DateTimeOffset At { get; set; } = Now;

        public World(IReadOnlyList<string>? uploads = null, string? nextPage = null)
        {
            Tokens.Setup(t => t.GetFreshAccessTokenAsync(Platform.YouTube, CredentialPurpose.Analytics, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<string>.Success(Token));
            YouTube.Setup(c => c.GetChannelAsync(Token, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new YouTubeChannelStats(10, 1000, Uploads.Length, "UUowner"));
            YouTube.Setup(c => c.GetUploadsPageAsync("UUowner", It.IsAny<string?>(), Token, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new YouTubePlaylistPage(uploads ?? Uploads, nextPage));
            YouTube.Setup(c => c.RunAnalyticsReportAsync(It.IsAny<YouTubeReportRequest>(), Token, It.IsAny<CancellationToken>()))
                .Callback<YouTubeReportRequest, string, CancellationToken>((r, _, _) => Reports.Add(r))
                .ReturnsAsync(new YouTubeReportResult(
                    [new("video", "DIMENSION"), new("creatorContentType", "DIMENSION"), new("views", "METRIC")],
                    [.. Reported.Select(r => (IReadOnlyList<string>)[r.Id, r.Type, "100"])]));
            YouTube.Setup(c => c.GetVideoLengthsAsync(It.IsAny<IReadOnlyList<string>>(), Token, It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<string> ids, string _, CancellationToken _) =>
                    [.. Reported.Where(r => ids.Contains(r.Id)).Select(r => new YouTubeVideoLength(r.Id, r.Seconds))]);
        }

        public Task<Result<PBA.Application.Features.ChannelAnalytics.Dtos.ShortGuessCheckDto>> RunAsync()
        {
            var settings = new Mock<IFormatPredictorSettingsReader>();
            settings.Setup(r => r.Read()).Returns(Settings() with { Now = At });
            return new GetShortGuessCheck.Handler(YouTube.Object, Tokens.Object, settings.Object, Cache)
                .Handle(new GetShortGuessCheck.Query(), CancellationToken.None);
        }
    }

    // Each check spends up to about 45 units of the owner's Google quota, so a reload or a polling tab must not repeat
    // it: a good answer is kept for ShortGuessCheckCache.Fresh, then worked out again. A failure is never kept. Only
    // the channel lookup (1 unit) runs each time, so the kept answer is only ever shown for the channel it was made for.
    [Fact]
    public async Task Check_RepeatedWithinTenMinutes_CallsYouTubeOnce_ThenAgainAfter()
    {
        var w = new World();
        var first = (await w.RunAsync()).Value!;
        w.At = Now.Add(ShortGuessCheckCache.Fresh).AddSeconds(-1);
        var again = (await w.RunAsync()).Value!;

        Assert.Same(first, again);
        Assert.Single(w.Reports);
        w.YouTube.Verify(c => c.GetUploadsPageAsync(It.IsAny<string>(), It.IsAny<string?>(), Token, It.IsAny<CancellationToken>()), Times.Once);

        w.At = Now.Add(ShortGuessCheckCache.Fresh);
        var later = (await w.RunAsync()).Value!;
        Assert.Equal(w.At, later.ComputedAt);
        Assert.Equal(2, w.Reports.Count);
    }

    // Reconnecting a different channel inside the 10 minutes must not show the old channel's table.
    [Fact]
    public async Task Check_ChannelChangedWithinTenMinutes_ChecksTheNewChannel()
    {
        var w = new World();
        var first = (await w.RunAsync()).Value!;
        w.YouTube.Setup(c => c.GetChannelAsync(Token, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new YouTubeChannelStats(1, 10, 1, "UUother"));
        w.YouTube.Setup(c => c.GetUploadsPageAsync("UUother", It.IsAny<string?>(), Token, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new YouTubePlaylistPage(["short-ok"], null));
        w.At = Now.AddMinutes(1);

        var other = (await w.RunAsync()).Value!;

        Assert.NotSame(first, other);
        Assert.Equal((1, 2), (other.Uploads, w.Reports.Count));
    }

    [Fact]
    public async Task Check_AfterAFailure_TriesAgainAtOnce()
    {
        var w = new World();
        w.YouTube.SetupSequence(c => c.GetChannelAsync(Token, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("down"))
            .ReturnsAsync(new YouTubeChannelStats(10, 1000, Uploads.Length, "UUowner"));

        Assert.Equal(GetShortGuessCheck.Unavailable, (await w.RunAsync()).Errors[0]);
        Assert.True((await w.RunAsync()).IsSuccess);
    }

    // Any failure answers with the fixed text, never an exception: the token read, and an HTTP timeout, which throws
    // TaskCanceledException although the request itself wasn't cancelled.
    [Fact]
    public async Task Check_TokenReadThrows_GivesTheFixedReason()
    {
        var w = new World();
        w.Tokens.Setup(t => t.GetFreshAccessTokenAsync(Platform.YouTube, CredentialPurpose.Analytics, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("could not decrypt"));

        Assert.Equal([GetShortGuessCheck.Unavailable], (await w.RunAsync()).Errors);
    }

    [Fact]
    public async Task Check_HttpTimeout_GivesTheFixedReason()
    {
        var w = new World();
        w.YouTube.Setup(c => c.GetChannelAsync(Token, It.IsAny<CancellationToken>())).ThrowsAsync(new TaskCanceledException("timeout"));

        Assert.Equal([GetShortGuessCheck.Unavailable], (await w.RunAsync()).Errors);
    }

    [Fact]
    public async Task Check_EachKindOfVideo_LandsInItsOwnCell()
    {
        var check = (await new World().RunAsync()).Value!;

        Assert.Equal(180, check.MaxSeconds);
        Assert.Equal((2, 1, 1, 1), (check.Counts.ShortsGuessedShort, check.Counts.LongGuessedShort,
            check.Counts.ShortsGuessedLong, check.Counts.LongGuessedLong));
        Assert.Equal((1, 1, 1, 1), (check.LiveStreams, check.Stories, check.Unspecified, check.NoLength));
        Assert.Equal((Uploads.Length, Reported.Length, 1, false), (check.Uploads, check.Reported, check.NoAnalyticsRow, check.UploadsCapped));
    }

    [Fact]
    public async Task Check_ErrorShares_UseTheJeffreysRangeOfEachGuess()
    {
        var check = (await new World().RunAsync()).Value!;

        // Guessed Short: two Shorts and one long video, so one of three is wrong. Guessed long: one of two.
        var shortRange = Jeffreys.Interval(1, 3);
        var longRange = Jeffreys.Interval(1, 2);
        Assert.Equal((3, 1, shortRange.Estimate, shortRange.Low, shortRange.High),
            (check.GuessedShort.Videos, check.GuessedShort.Wrong, check.GuessedShort.Share!.Value, check.GuessedShort.Low!.Value,
                check.GuessedShort.High!.Value));
        Assert.Equal((2, 1, longRange.Estimate), (check.GuessedLong.Videos, check.GuessedLong.Wrong, check.GuessedLong.Share!.Value));
    }

    [Fact]
    public async Task Check_AsksForTheTopVideosReport_OnTheConnectedChannelOnly()
    {
        var w = new World();
        await w.RunAsync();

        var request = Assert.Single(w.Reports);
        Assert.Equal(("channel==MINE", "video,creatorContentType", "-views", 200, new DateOnly(2019, 1, 1), DateOnly.FromDateTime(Now.UtcDateTime)),
            (request.Ids, request.Dimensions, request.Sort, request.MaxResults!.Value, request.StartDate, request.EndDate));
    }

    [Fact]
    public void Table_NoVideoGivenAGuess_HasNoShare_AndARepeatedRowCountsOnce()
    {
        var table = ShortGuessTable.Build(new ShortGuessTable.Inputs(["a"], false,
            [("a", "LIVE_STREAM"), ("a", "LIVE_STREAM")], new Dictionary<string, int?>(), 180,
            new DateOnly(2019, 1, 1), new DateOnly(2026, 7, 1), Now));

        Assert.Equal((1, 1, 0), (table.Reported, table.LiveStreams, table.NoAnalyticsRow));
        Assert.Equal((0, null), (table.GuessedShort.Videos, table.GuessedShort.Share));
    }

    [Fact]
    public async Task Check_StopsListingUploads_AtThePageCap_AndSaysSo()
    {
        var w = new World(["x"], nextPage: "more");

        var check = (await w.RunAsync()).Value!;

        Assert.True(check.UploadsCapped);
        Assert.Equal(GetShortGuessCheckLimits.MaxUploadPages, check.Uploads);
        Assert.Contains(check.Limits, l => l.Contains("newest", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Check_YouTubeFails_ReturnsTheFixedReason_NotTheErrorText()
    {
        var w = new World();
        w.YouTube.Setup(c => c.RunAnalyticsReportAsync(It.IsAny<YouTubeReportRequest>(), Token, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("internal detail"));

        var result = await w.RunAsync();

        Assert.Equal(GetShortGuessCheck.Unavailable, Assert.Single(result.Errors));
    }

    [Fact]
    public async Task Check_ReportWithoutTheContentTypeColumn_IsRefused()
    {
        var w = new World();
        w.YouTube.Setup(c => c.RunAnalyticsReportAsync(It.IsAny<YouTubeReportRequest>(), Token, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new YouTubeReportResult([new("video", "DIMENSION"), new("views", "METRIC")], []));

        Assert.Equal(GetShortGuessCheck.UnexpectedReport, Assert.Single((await w.RunAsync()).Errors));
        // The report is asked first, so a bad one costs no uploads pages (1 quota unit each, up to 40) on every retry.
        w.YouTube.Verify(c => c.GetUploadsPageAsync(It.IsAny<string>(), It.IsAny<string?>(), Token, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Check_NotConnected_MakesNoYouTubeCall()
    {
        var w = new World();
        w.Tokens.Setup(t => t.GetFreshAccessTokenAsync(Platform.YouTube, CredentialPurpose.Analytics, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<string>.Fail("YouTube analytics is not connected."));

        Assert.False((await w.RunAsync()).IsSuccess);
        w.YouTube.VerifyNoOtherCalls();
    }
}
