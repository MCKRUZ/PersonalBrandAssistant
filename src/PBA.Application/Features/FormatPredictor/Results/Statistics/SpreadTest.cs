using MathNet.Numerics.Distributions;

namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// Does format make any difference? (slice 5 plan 4.4.) The statistic is the grid's likelihood ratio; its
/// p-value comes from a parametric bootstrap. Each fake dataset draws every format's count from the pooled
/// rate and the real channel counts, and is scored on the observed data's grid and tables, as the prototype
/// does. The textbook boundary formula is unreliable at 5 channels per format and at rare levels, so it is
/// not used. Run on the headline view only, never on splits.
/// </summary>
public static class SpreadTest
{
    public const int DefaultRuns = 500;

    public static SpreadTestResult Run(BetaBinomialGrid grid, IReadOnlyList<FormatCount> counts, int runs, int seed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(runs, 1);
        var successes = counts.Sum(c => c.Successes);
        var channels = counts.Sum(c => c.Channels);
        if (successes == 0 || successes == channels)
        {
            return new SpreadTestResult(0, 1, 0, true);
        }

        var observed = grid.LikelihoodRatio(counts);
        var pooled = successes / (double)channels;
        var random = new Random(seed);
        var atLeast = 0;
        var fake = new FormatCount[counts.Count];
        for (var run = 0; run < runs; run++)
        {
            for (var g = 0; g < counts.Count; g++)
            {
                fake[g] = new FormatCount(Binomial.Sample(random, pooled, counts[g].Channels), counts[g].Channels);
            }

            atLeast += grid.LikelihoodRatio(fake) >= observed ? 1 : 0;
        }

        return new SpreadTestResult(observed, (1 + atLeast) / (double)(runs + 1), runs, false);
    }
}
