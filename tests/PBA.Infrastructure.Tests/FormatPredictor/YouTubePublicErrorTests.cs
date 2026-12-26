using System.Net;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Each Google failure must become the code that makes the collector do the right thing (plan slice 6,
// section 3): a bad key stops the pass, an outage stops the step without splitting, a bad ID splits. No
// exception may escape except a cancellation the caller asked for, and the key may never appear in a log
// or an error text, even when Google's own message echoes it, and travels only in its header, never a URL.
public class YouTubePublicErrorTests
{
    public static TheoryData<int, string?, string?, string> GoogleAnswers() => new()
    {
        { 403, "quotaExceeded", null, PublicChannelErrorCodes.QuotaExceeded },
        { 403, "rateLimitExceeded", null, PublicChannelErrorCodes.RateLimited },
        { 403, "userRateLimitExceeded", null, PublicChannelErrorCodes.RateLimited },
        { 429, "rateLimitExceeded", null, PublicChannelErrorCodes.RateLimited },
        { 429, null, null, PublicChannelErrorCodes.RateLimited },
        { 404, "playlistNotFound", null, PublicChannelErrorCodes.NotFound },
        { 404, "channelNotFound", null, PublicChannelErrorCodes.NotFound },
        { 404, "videoNotFound", null, PublicChannelErrorCodes.NotFound },
        { 400, "keyInvalid", null, PublicChannelErrorCodes.Misconfigured },
        { 400, "keyExpired", null, PublicChannelErrorCodes.Misconfigured },
        { 403, "accessNotConfigured", null, PublicChannelErrorCodes.Misconfigured },
        { 403, "ipRefererBlocked", null, PublicChannelErrorCodes.Misconfigured },
        { 400, "badRequest", "API_KEY_INVALID", PublicChannelErrorCodes.Misconfigured },
        { 403, "forbidden", "API_KEY_SERVICE_BLOCKED", PublicChannelErrorCodes.Misconfigured },
        { 403, "forbidden", "API_KEY_IP_ADDRESS_BLOCKED", PublicChannelErrorCodes.Misconfigured },
        { 403, "forbidden", "SERVICE_DISABLED", PublicChannelErrorCodes.Misconfigured },
        { 403, "forbidden", "CONSUMER_SUSPENDED", PublicChannelErrorCodes.Misconfigured },
        { 401, null, null, PublicChannelErrorCodes.Misconfigured },
        { 500, "backendError", null, PublicChannelErrorCodes.Transient },
        { 503, null, null, PublicChannelErrorCodes.Transient },
        { 403, "forbidden", null, PublicChannelErrorCodes.Upstream },
        { 400, "invalidParameter", null, PublicChannelErrorCodes.Upstream },
        { 404, null, null, PublicChannelErrorCodes.Upstream },
    };

    [Theory]
    [MemberData(nameof(GoogleAnswers))]
    public async Task EveryMethod_GoogleError_MapsToItsCode(int status, string? reason, string? detailReason, string expected)
    {
        foreach (var call in Calls())
        {
            using var h = new LiveClientHarness(FakeYouTubeHandler.Error(status, reason, "Something failed.", detailReason));

            var result = await call(h);

            Assert.Equal(expected, PublicChannelErrorCodes.CodeOf(result));
        }
    }

    // The SDK's own back-off is off, so a 503 is one request; the retry belongs to RetryTransient.
    [Fact]
    public async Task ServerError_IsExactlyOneRequest()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Error(503, "backendError"));

        var result = await h.Client.GetVideoStatsAsync(["FIXTURE_V1"], default);

        Assert.Equal(PublicChannelErrorCodes.Transient, PublicChannelErrorCodes.CodeOf(result));
        Assert.Single(h.Http.Requests);
    }

    [Fact]
    public async Task ServerError_WithAnHtmlBody_IsTransient()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(
            HttpStatusCode.BadGateway, "<html><body>502 Bad Gateway</body></html>", "text/html"));

        Assert.Equal(PublicChannelErrorCodes.Transient,
            PublicChannelErrorCodes.CodeOf(await h.Client.GetChannelsAsync(["FIXTURE_C1"], default)));
    }

    [Fact]
    public async Task UnreadableSuccessBody_IsTransient()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Answer(HttpStatusCode.OK, "{\"items\": [ not json"));

        Assert.Equal(PublicChannelErrorCodes.Transient,
            PublicChannelErrorCodes.CodeOf(await h.Client.GetVideoStatsAsync(["FIXTURE_V1"], default)));
    }

    [Fact]
    public async Task NetworkError_IsTransient()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Throws(new HttpRequestException("No such host is known.")));

        Assert.Equal(PublicChannelErrorCodes.Transient,
            PublicChannelErrorCodes.CodeOf(await h.Client.GetUploadsPageAsync("FIXTURE_UU1", null, default)));
    }

    [Fact]
    public async Task UnexpectedException_IsUpstream_NotThrown()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Throws(new InvalidOperationException("Unexpected.")));

        Assert.Equal(PublicChannelErrorCodes.Upstream,
            PublicChannelErrorCodes.CodeOf(await h.Client.GetVideoDetailsAsync(["FIXTURE_V1"], default)));
    }

    // A timeout surfaces as a cancellation nobody asked for. It must be Transient, not an exception that
    // could reach the hosted service and stop the whole API.
    [Fact]
    public async Task Timeout_WithTheCallersTokenLive_IsTransient()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Hanging(), TimeSpan.FromMilliseconds(200));
        using var live = new CancellationTokenSource();

        var result = await h.Client.GetVideoStatsAsync(["FIXTURE_V1"], live.Token);

        Assert.Equal(PublicChannelErrorCodes.Transient, PublicChannelErrorCodes.CodeOf(result));
        Assert.Single(h.Http.Requests);
    }

    [Fact]
    public async Task CallerCancels_Throws()
    {
        using var h = new LiveClientHarness(FakeYouTubeHandler.Hanging());
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Client.GetVideoStatsAsync(["FIXTURE_V1"], cts.Token));
    }

    // Google's message, its details and the network error all echo the key here, so the test can only pass
    // if the client keeps every piece of text it didn't write out of results and logs.
    [Fact]
    public async Task KeyNeverAppears_InAnErrorTextOrALog()
    {
        var echo = $"Consumer 'api_key:{LiveClientHarness.Key}' has been suspended.";
        FakeYouTubeHandler[] answers =
        [
            FakeYouTubeHandler.Error(403, "forbidden", echo, "CONSUMER_SUSPENDED"),
            FakeYouTubeHandler.Error(400, "keyInvalid", echo),
            FakeYouTubeHandler.Error(500, null, echo),
            FakeYouTubeHandler.Answer(HttpStatusCode.OK, $"{{\"items\":[ {echo}"),
            FakeYouTubeHandler.Throws(new HttpRequestException(echo)),
            FakeYouTubeHandler.Throws(new InvalidOperationException(echo)),
            FakeYouTubeHandler.Error(403, LiveClientHarness.Key, echo, LiveClientHarness.Key),
        ];

        foreach (var answer in answers)
        {
            using var h = new LiveClientHarness(answer);
            foreach (var call in Calls())
            {
                var result = await call(h);
                Assert.False(result.IsSuccess);
                Assert.DoesNotContain(result.Errors, e => e.Contains(LiveClientHarness.Key));
            }

            Assert.NotEmpty(h.Log.Entries);
            Assert.DoesNotContain(h.Http.Requests, u => u.ToString().Contains(LiveClientHarness.Key));
            Assert.All(h.Http.KeyHeaders, k => Assert.Equal(LiveClientHarness.Key, k));
            Assert.DoesNotContain(h.Log.Entries, e => e.Message.Contains(LiveClientHarness.Key)
                || (e.Exception?.ToString().Contains(LiveClientHarness.Key) ?? false));
        }
    }

    private static IEnumerable<Func<LiveClientHarness, Task<Result>>> Calls() =>
    [
        async h => await h.Client.SearchVideosAsync(new SearchRequest("q", DateTimeOffset.UnixEpoch, null), default),
        async h => await h.Client.GetChannelsAsync(["FIXTURE_C1"], default),
        async h => await h.Client.GetUploadsPageAsync("FIXTURE_UU1", null, default),
        async h => await h.Client.GetVideoStatsAsync(["FIXTURE_V1"], default),
        async h => await h.Client.GetVideoDetailsAsync(["FIXTURE_V1"], default),
    ];
}
