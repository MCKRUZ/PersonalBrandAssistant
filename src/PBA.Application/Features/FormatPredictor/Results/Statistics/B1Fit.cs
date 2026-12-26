using MathNet.Numerics.Distributions;

namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// B1's draws (slice 5 plan 4.3): each draw picks a grid point by its weight, then every format's rate from
/// Beta(a + k, b + n - k). Rates are stored draw-major. Every figure here is a summary of these draws.
/// </summary>
public sealed class B1Fit
{
    private readonly int[] _points;
    private readonly double[] _rates;

    internal B1Fit(BetaBinomialGrid grid, IReadOnlyList<FormatCount> counts, int[] points, double[] rates)
    {
        Grid = grid;
        Counts = counts;
        _points = points;
        _rates = rates;
    }

    public BetaBinomialGrid Grid { get; }

    public IReadOnlyList<FormatCount> Counts { get; }

    public int Formats => Counts.Count;

    public int Draws => _points.Length;

    public double Rate(int draw, int format) => _rates[(draw * Formats) + format];

    public double Mean(int format) => Column(format).Average();

    /// <summary>The 5th to 95th percentile of the format's draws, with the draws' mean as the estimate.</summary>
    public RateRange Range(int format)
    {
        var sorted = Column(format);
        Array.Sort(sorted);
        var tail = (1 - Jeffreys.Level) / 2;
        return new RateRange(sorted.Average(), Quantiles.OfSorted(sorted, tail), Quantiles.OfSorted(sorted, 1 - tail));
    }

    public double ProbabilityAbove(int format, double value) => Column(format).Count(r => r > value) / (double)Draws;

    public double ProbabilityBest(int format)
    {
        var best = 0;
        for (var d = 0; d < Draws; d++)
        {
            var mine = Rate(d, format);
            var isBest = true;
            for (var g = 0; g < Formats && isBest; g++)
            {
                isBest = g == format || Rate(d, g) < mine;
            }

            best += isBest ? 1 : 0;
        }

        return best / (double)Draws;
    }

    /// <summary>The format with the highest mean; ties go to the lower index.</summary>
    public int Leader() => Enumerable.Range(0, Formats).MaxBy(Mean);

    /// <summary>The smallest share of draws in which the format beats one other format, over every other.</summary>
    public double BeatsEveryOther(int format) => BeatsEveryOther(format, Column(format));

    /// <summary>
    /// Redraws one format's rates with new counts, keeping every draw's grid point: the grid weights are held
    /// fixed. The other formats' draws are untouched. Used by "what would change our minds".
    /// </summary>
    public double[] Redraw(int format, FormatCount count, int seed)
    {
        var random = new Random(seed);
        var column = new double[Draws];
        for (var d = 0; d < Draws; d++)
        {
            var point = _points[d];
            column[d] = Beta.Sample(random, Grid.A(point) + count.Successes, Grid.B(point) + count.Failures);
        }

        return column;
    }

    public double BeatsEveryOther(int format, double[] column)
    {
        var lowest = 1.0;
        for (var g = 0; g < Formats; g++)
        {
            if (g == format)
            {
                continue;
            }

            var wins = 0;
            for (var d = 0; d < Draws; d++)
            {
                wins += column[d] > Rate(d, g) ? 1 : 0;
            }

            lowest = Math.Min(lowest, wins / (double)Draws);
        }

        return lowest;
    }

    private double[] Column(int format)
    {
        var column = new double[Draws];
        for (var d = 0; d < Draws; d++)
        {
            column[d] = Rate(d, format);
        }

        return column;
    }
}
