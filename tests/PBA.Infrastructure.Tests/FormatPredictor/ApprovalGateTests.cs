using System.Reflection;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Until YouTube approves PBA, a live source must be unreachable. The gate is checked by reflection over
// the whole interface, so a data method added later is covered without anyone remembering to add it here.
public class ApprovalGateTests
{
    private static ApprovalGatedPublicChannelDataSource Gate(IPublicChannelDataSource inner,
        bool enabled, bool approved, string? reference) =>
        new(inner, new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions
        {
            Enabled = enabled, DerivedMetricsApproved = approved, ApprovalReference = reference,
            Source = FormatPredictorSource.YouTubeApi,
        }));

    private static async Task AssertEveryDataMethodRefused(IPublicChannelDataSource gate, Mock<IPublicChannelDataSource> inner)
    {
        var methods = typeof(IPublicChannelDataSource).GetMethods().Where(m => !m.IsSpecialName).ToList();
        Assert.NotEmpty(methods);
        foreach (var method in methods)
        {
            var args = method.GetParameters()
                .Select(p => p.ParameterType == typeof(CancellationToken) ? (object?)CancellationToken.None : null)
                .ToArray();
            var task = (Task)method.Invoke(gate, args)!;
            await task;
            var result = (Result)task.GetType().GetProperty(nameof(Task<int>.Result))!.GetValue(task)!;
            Assert.Equal(PublicChannelErrorCodes.NotApproved, PublicChannelErrorCodes.CodeOf(result));
        }

        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task Gate_NotApproved_EveryInterfaceMethodMakesZeroInnerCalls()
    {
        var inner = new Mock<IPublicChannelDataSource>(MockBehavior.Strict);
        await AssertEveryDataMethodRefused(Gate(inner.Object, enabled: true, approved: false, "ref"), inner);
    }

    [Fact]
    public async Task Gate_EnabledFalse_ZeroInnerCalls()
    {
        var inner = new Mock<IPublicChannelDataSource>(MockBehavior.Strict);
        await AssertEveryDataMethodRefused(Gate(inner.Object, enabled: false, approved: true, "2027-03-01 ticket 1"), inner);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Gate_ApprovedWithoutReference_ZeroInnerCalls(string? reference)
    {
        var inner = new Mock<IPublicChannelDataSource>(MockBehavior.Strict);
        await AssertEveryDataMethodRefused(Gate(inner.Object, enabled: true, approved: true, reference), inner);
    }

    [Fact]
    public async Task Gate_AllConditionsMet_PassesThrough()
    {
        var search = Result<SearchPage>.Success(new SearchPage([], null));
        IReadOnlyList<ChannelFacts> noChannels = [];
        var channels = Result<IReadOnlyList<ChannelFacts>>.Success(noChannels);
        var uploads = Result<UploadsPage>.Success(new UploadsPage([], null));
        var inner = new Mock<IPublicChannelDataSource>(MockBehavior.Strict);
        inner.Setup(s => s.SearchVideosAsync(It.IsAny<SearchRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(search);
        inner.Setup(s => s.GetChannelsAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync(channels);
        inner.Setup(s => s.GetUploadsPageAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(uploads);
        var gate = Gate(inner.Object, enabled: true, approved: true, "2027-03-01 ticket 12345");

        Assert.Same(search, await gate.SearchVideosAsync(new SearchRequest("q", DateTimeOffset.UnixEpoch, null), default));
        Assert.Same(channels, await gate.GetChannelsAsync(["UC1"], default));
        Assert.Same(uploads, await gate.GetUploadsPageAsync("UU1", null, default));
    }
}
