using MathNet.Numerics;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Results;

// B1's model. The C# grid must be the prototype's grid: the thresholds in PlantedCohortTests were measured
// on the prototype, so a different grid would test a method nobody measured.
public class HierarchicalBetaBinomialTests
{
    private static FormatCount[] Counts(int[] k, int[] n) => [.. k.Zip(n, (s, c) => new FormatCount(s, c))];

    // Reference values: planning/format-predictor/prototypes/b1_prototype.py, weights() and lr_stat(), which
    // use no random numbers. The three datasets settle at widenings 2, 1 and 4.
    public static TheoryData<int[], int[], double[], double, double, double> PrototypeAgreement => new()
    {
        { [1, 3, 0, 7, 2], [10, 20, 5, 30, 12], [0.136423384532598, 0.161939255804825, 0.100406748515281, 0.227133267506997, 0.178509892656187], 0, 2, 8.24164e-07 },
        { [0, 0, 1], [50, 50, 50], [0.00324793435918582, 0.00324793435918582, 0.0224908845895733], 0, 1, 0.00073492 },
        { [20, 2, 3, 1], [50, 50, 50, 50], [0.391326619247525, 0.0477308273826995, 0.0668194824863009, 0.0286421722790981], 26.2008113326266, 4, 1.67562e-08 },
    };

    [Theory]
    [MemberData(nameof(PrototypeAgreement))]
    public void Grid_MatchesPrototype(int[] k, int[] n, double[] means, double ratio, double widening, double edge)
    {
        var counts = Counts(k, n);
        var grid = BetaBinomialGrid.Fit(counts);

        Assert.Equal(widening, grid.Widening);
        Assert.Equal(edge, grid.EdgeWeight, edge * 1e-4);
        Assert.Equal(ratio, grid.LikelihoodRatio(counts), 1e-6);
        Assert.All(counts.Zip(means), x => Assert.Equal(x.Second, grid.PosteriorMean(x.First), 1e-10));
    }

    // The running-sum tables must equal the direct formula: log B(a + k, b + n - k) - log B(a, b).
    [Fact]
    public void LogLikelihood_TableMethod_MatchesDirectLogBeta()
    {
        var counts = Counts([1, 3, 0, 7, 2], [10, 20, 5, 30, 12]);
        var grid = BetaBinomialGrid.Fit(counts);

        foreach (var point in new[] { 0, 59, 1234, 1799, 3540, 3599 })
        {
            var (a, b) = (grid.A(point), grid.B(point));
            var direct = counts.Sum(c => SpecialFunctions.BetaLn(a + c.Successes, b + c.Failures) - SpecialFunctions.BetaLn(a, b));
            Assert.Equal(direct, grid.LogLikelihood(point, counts), Math.Abs(direct) * 1e-10);
        }
    }

    // Without widening the prototype found up to 7.3% of the weight at the edge in the rare-level world.
    [Fact]
    public void Grid_RareLevel_WidensUntilEdgesHoldUnderLimit()
    {
        var counts = Counts([.. Enumerable.Repeat(0, 39), 1], [.. Enumerable.Repeat(50, 40)]);
        var grid = BetaBinomialGrid.Fit(counts);

        Assert.True(grid.EdgeWeight < BetaBinomialGrid.EdgeWeightLimit, $"edge {grid.EdgeWeight}");
        Assert.Equal(1.0, grid.Weights.Sum(), 1e-12);
    }

    [Fact]
    public void Fit_DrawMeans_MatchExactPosteriorMeans()
    {
        var counts = Counts([1, 3, 0, 7, 2], [10, 20, 5, 30, 12]);

        var fit = B1Estimator.Fit(counts, 8000, seed: 11);

        Assert.All(Enumerable.Range(0, counts.Length),
            g => Assert.Equal(fit.Grid.PosteriorMean(counts[g]), fit.Mean(g), 0.004));
    }

    [Fact]
    public void Fit_SameSeed_SameFigures_DifferentSeed_Differs()
    {
        var counts = Counts([2, 9], [20, 30]);

        var (one, two, other) = (B1Estimator.Fit(counts, 500, 7), B1Estimator.Fit(counts, 500, 7), B1Estimator.Fit(counts, 500, 8));

        Assert.Equal(one.Range(1), two.Range(1));
        Assert.NotEqual(one.Range(1), other.Range(1));
    }

    [Theory]
    [InlineData(50)]
    [InlineData(0)]
    public void Fit_AllSucceedOrAllFail_SaneRanges(int successes)
    {
        var counts = Counts([successes, successes, successes], [50, 50, 50]);

        var fit = B1Estimator.Fit(counts, 2000, 3);

        Assert.All(Enumerable.Range(0, 3), g =>
        {
            var r = fit.Range(g);
            Assert.InRange(r.Low, 0, r.Estimate);
            Assert.InRange(r.High, r.Estimate, 1);
            Assert.True(r.High - r.Low < 0.2, $"{r}");
        });
    }

    [Fact]
    public void Fit_NoFormatsOrFormatWithoutChannels_Throws()
    {
        Assert.Throws<ArgumentException>(() => B1Estimator.Fit([], 100, 1));
        Assert.Throws<ArgumentException>(() => B1Estimator.Fit(Counts([1, 0], [5, 0]), 100, 1));
    }

    [Fact]
    public void Fit_ProbabilitiesAgreeWithDraws()
    {
        var counts = Counts([20, 2, 3], [50, 50, 50]);

        var fit = B1Estimator.Fit(counts, 4000, 5);

        Assert.Equal(0, fit.Leader());
        Assert.True(fit.ProbabilityBest(0) > 0.99);
        Assert.Equal(1.0, Enumerable.Range(0, 3).Sum(fit.ProbabilityBest), 1e-9);
        Assert.True(fit.BeatsEveryOther(0) <= Math.Min(fit.ProbabilityAbove(0, fit.Mean(1)), 1));
        Assert.True(fit.ProbabilityAbove(1, fit.Mean(0)) < 0.01);
    }
}
