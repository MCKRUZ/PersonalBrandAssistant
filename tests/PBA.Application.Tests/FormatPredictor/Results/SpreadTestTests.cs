using PBA.Application.Features.FormatPredictor.Results.Statistics;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Results;

// "Does format make any difference?" must say no when every format did the same, and must not run at all
// when nothing varies: then there is no spread to see.
public class SpreadTestTests
{
    private static FormatCount[] Same(int formats, int k, int n) => [.. Enumerable.Repeat(new FormatCount(k, n), formats)];

    [Fact]
    public void Run_IdenticalCounts_LargeP()
    {
        var counts = Same(10, 5, 50);

        var result = SpreadTest.Run(BetaBinomialGrid.Fit(counts), counts, 100, 1);

        Assert.False(result.Skipped);
        Assert.True(result.P > 0.5, $"p {result.P}");
        Assert.False(result.Detected(0.10));
    }

    [Fact]
    public void Run_OneFormatFarAhead_Detected()
    {
        FormatCount[] counts = [new(35, 100), .. Same(9, 10, 100)];

        var result = SpreadTest.Run(BetaBinomialGrid.Fit(counts), counts, 100, 1);

        Assert.True(result.Detected(0.10), $"p {result.P}");
        Assert.Equal(1 / 101.0, result.P, 1e-12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void Run_AllSucceedOrAllFail_SkippedWithPOne(int k)
    {
        var counts = Same(4, k, 50);

        var result = SpreadTest.Run(BetaBinomialGrid.Fit(counts), counts, 100, 1);

        Assert.Equal((true, 1.0), (result.Skipped, result.P));
    }

    [Fact]
    public void Run_SameSeed_SameP()
    {
        FormatCount[] counts = [new(9, 50), new(4, 50), new(6, 50), new(2, 50)];
        var grid = BetaBinomialGrid.Fit(counts);

        Assert.Equal(SpreadTest.Run(grid, counts, 200, 9), SpreadTest.Run(grid, counts, 200, 9));
    }
}
