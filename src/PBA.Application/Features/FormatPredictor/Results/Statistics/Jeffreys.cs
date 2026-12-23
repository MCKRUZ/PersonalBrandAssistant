using MathNet.Numerics.Distributions;

namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// The Jeffreys interval for one share (slice 5 plan 4.2): the Beta(k + 0.5, n - k + 0.5) posterior. Its 5th
/// and 95th percentiles give the 90% range; at k = 0 the lower bound is 0 and at k = n the upper bound is 1
/// (Brown, Cai and DasGupta). The estimate is the posterior mean. Successes may be fractional, for the
/// "how many more channels" figure, which projects a raw rate forward.
/// </summary>
public static class Jeffreys
{
    public const double Level = 0.90;

    public static RateRange Interval(double successes, double channels)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channels);
        if (successes < 0 || successes > channels)
        {
            throw new ArgumentOutOfRangeException(nameof(successes), "Successes must lie between 0 and the channel count.");
        }

        var a = successes + 0.5;
        var b = channels - successes + 0.5;
        var tail = (1 - Level) / 2;
        var low = successes == 0 ? 0 : Beta.InvCDF(a, b, tail);
        var high = successes == channels ? 1 : Beta.InvCDF(a, b, 1 - tail);
        return new RateRange(a / (a + b), low, high);
    }
}
