using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Only an outage earns a second try, and only one: any other code already has its own handling (the
// splitter retries a bad batch, a stop code stops), and a cancelled pass must not send another call.
public class RetryTransientTests
{
    private static Mock<IPublicChannelDataSource> Inner(params string?[] codes)
    {
        var inner = new Mock<IPublicChannelDataSource>(MockBehavior.Strict);
        var answers = new Queue<string?>(codes);
        inner.Setup(s => s.GetVideoStatsAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => answers.Dequeue() is { } code
                ? PublicChannelErrorCodes.Failure<IReadOnlyList<VideoStats>>(code)
                : Result<IReadOnlyList<VideoStats>>.Success([]));
        return inner;
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData(PublicChannelErrorCodes.Transient, 2)]
    [InlineData(PublicChannelErrorCodes.Upstream, 1)]
    [InlineData(PublicChannelErrorCodes.RateLimited, 1)]
    [InlineData(PublicChannelErrorCodes.Misconfigured, 1)]
    public async Task Retry_OnlyTransient_GetsOneMoreTry(string? firstCode, int expectedCalls)
    {
        var inner = Inner(firstCode, PublicChannelErrorCodes.Transient);

        await new RetryTransientPublicChannelDataSource(inner.Object).GetVideoStatsAsync(["FIXTURE_V1"], default);

        inner.Verify(s => s.GetVideoStatsAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()),
            Times.Exactly(expectedCalls));
    }

    [Fact]
    public async Task Retry_TwoTransients_ReturnsTheSecond_NoThirdTry()
    {
        var inner = Inner(PublicChannelErrorCodes.Transient, PublicChannelErrorCodes.Transient, null);

        var result = await new RetryTransientPublicChannelDataSource(inner.Object).GetVideoStatsAsync(["FIXTURE_V1"], default);

        Assert.Equal(PublicChannelErrorCodes.Transient, PublicChannelErrorCodes.CodeOf(result));
        inner.Verify(s => s.GetVideoStatsAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Retry_CallerCancelled_NoSecondTry()
    {
        var inner = Inner(PublicChannelErrorCodes.Transient, null);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await new RetryTransientPublicChannelDataSource(inner.Object).GetVideoStatsAsync(["FIXTURE_V1"], cts.Token);

        inner.Verify(s => s.GetVideoStatsAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
