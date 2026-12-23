using PBA.Application.Features.FormatPredictor.Labelling;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// A channel is analysed under the format its own videos carry, not the query that found it (owner decision Q14).
public class ChannelFormatRuleTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private static ChannelFormat Assign(params Guid?[] labels) => ChannelFormatRule.Assign(labels);

    [Fact]
    public void Majority_IsAssigned() =>
        Assert.Equal(new ChannelFormat(ChannelFormatKind.Assigned, A), Assign(A, A, B));

    [Fact]
    public void ExactlyHalf_WithNoEqualRival_IsAssigned() =>
        Assert.Equal(new ChannelFormat(ChannelFormatKind.Assigned, A), Assign(A, A, B, null));

    [Fact]
    public void Tie_IsMixed() =>
        Assert.Equal(new ChannelFormat(ChannelFormatKind.Mixed, null), Assign(A, A, B, B));

    [Fact]
    public void NoValueReachingHalf_IsMixed() =>
        Assert.Equal(new ChannelFormat(ChannelFormatKind.Mixed, null), Assign(A, B, null, Guid.NewGuid(), Guid.NewGuid()));

    [Fact]
    public void FewerThanThree_IsTooFewLabels() =>
        Assert.Equal(new ChannelFormat(ChannelFormatKind.TooFewLabels, null), Assign(A, A));

    // "None of these" is a value: a channel mostly labelled none gets None, not a format.
    [Fact]
    public void NoneMajority_IsNone() =>
        Assert.Equal(new ChannelFormat(ChannelFormatKind.None, null), Assign(null, null, A));
}
