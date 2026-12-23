using PBA.Application.Features.FormatPredictor.Results.Statistics;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Results;

// B0's range. Reference values are scipy.stats.beta.ppf on Beta(k + 0.5, n - k + 0.5), including a = 0.5
// with a very large b, where a careless inverse loses all precision.
public class JeffreysTests
{
    [Theory]
    [InlineData(0, 10, 0.0454545454545455, 0, 0.170773108244848)]
    [InlineData(3, 50, 0.0686274509803922, 0.0219893042650759, 0.134416429389666)]
    [InlineData(5, 50, 0.107843137254902, 0.0468075619927183, 0.186410837761324)]
    [InlineData(50, 50, 0.990196078431373, 0.962498864859963, 1)]
    [InlineData(0, 100000, 4.9999500005e-06, 0, 1.92070616272484e-05)]
    [InlineData(1, 3, 0.375, 0.062412523857915, 0.764465958557378)]
    public void Interval_MatchesScipyReference(int k, int n, double estimate, double low, double high)
    {
        var range = Jeffreys.Interval(k, n);

        Assert.Equal(estimate, range.Estimate, 1e-12);
        Assert.Equal(low, range.Low, 1e-9);
        Assert.Equal(high, range.High, high * 1e-7);
    }

    // The handoff: "With 50 channels, a true 10% success rate is only known to within about 8 points either way."
    [Fact]
    public void Interval_FiftyChannelsAtTenPercent_AboutEightPointsEitherWay()
    {
        Assert.InRange(Jeffreys.Interval(5, 50).HalfWidth, 0.065, 0.085);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(11, 10)]
    public void Interval_SuccessesOutsideRange_Throws(double k, double n)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Jeffreys.Interval(k, n));
    }
}
