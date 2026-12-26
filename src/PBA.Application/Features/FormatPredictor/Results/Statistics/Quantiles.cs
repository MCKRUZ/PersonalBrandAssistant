namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>Linear-interpolation quantiles of a sorted sample (R type 7, numpy's default), as the prototype.</summary>
internal static class Quantiles
{
    public static double OfSorted(ReadOnlySpan<double> sorted, double q)
    {
        if (sorted.IsEmpty)
        {
            throw new ArgumentException("No values.", nameof(sorted));
        }

        var position = q * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = Math.Min(lower + 1, sorted.Length - 1);
        return sorted[lower] + ((position - lower) * (sorted[upper] - sorted[lower]));
    }
}
