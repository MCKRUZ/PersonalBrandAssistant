using PBA.Application.Features.FormatPredictor.Tracking;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// "Likely Short" is a guess from duration alone. Unknown or zero durations (live, upcoming) stay unknown
// rather than being counted as Shorts.
public class LikelyShortRuleTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(0, null)]
    [InlineData(1, true)]
    [InlineData(180, true)]
    [InlineData(181, false)]
    [InlineData(3_600, false)]
    public void IsLikelyShort_Table_DurationAgainstCutoff(int? seconds, bool? expected) =>
        Assert.Equal(expected, LikelyShortRule.IsLikelyShort(seconds, 180));

    [Fact]
    public void IsLikelyShort_UsesConfiguredCutoff()
    {
        Assert.True(LikelyShortRule.IsLikelyShort(60, 60));
        Assert.False(LikelyShortRule.IsLikelyShort(61, 60));
    }
}
