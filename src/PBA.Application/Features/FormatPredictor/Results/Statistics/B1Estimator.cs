using MathNet.Numerics.Distributions;

namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// B1: a success rate per format, pulled toward the overall rate when its sample is small (slice 5 plan 4.3).
/// Formats with no channels are left out by the caller and shown as "no channels yet". The seed is fixed,
/// so the same counts always give the same figures.
/// </summary>
public static class B1Estimator
{
    public const int DefaultDraws = 8000;

    public static B1Fit Fit(IReadOnlyList<FormatCount> counts, int draws, int seed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(draws, 1);
        var grid = BetaBinomialGrid.Fit(counts);
        var cumulative = Cumulative(grid.Weights);
        var random = new Random(seed);
        var points = new int[draws];
        var rates = new double[draws * counts.Count];
        for (var d = 0; d < draws; d++)
        {
            var point = Pick(cumulative, random.NextDouble());
            points[d] = point;
            for (var g = 0; g < counts.Count; g++)
            {
                var c = counts[g];
                rates[(d * counts.Count) + g] = Beta.Sample(random, grid.A(point) + c.Successes, grid.B(point) + c.Failures);
            }
        }

        return new B1Fit(grid, counts, points, rates);
    }

    private static double[] Cumulative(IReadOnlyList<double> weights)
    {
        var cumulative = new double[weights.Count];
        var sum = 0.0;
        for (var i = 0; i < weights.Count; i++)
        {
            sum += weights[i];
            cumulative[i] = sum;
        }

        return cumulative;
    }

    private static int Pick(double[] cumulative, double u)
    {
        var target = u * cumulative[^1];
        var index = Array.BinarySearch(cumulative, target);
        index = index < 0 ? ~index : index;
        return Math.Min(index, cumulative.Length - 1);
    }
}
