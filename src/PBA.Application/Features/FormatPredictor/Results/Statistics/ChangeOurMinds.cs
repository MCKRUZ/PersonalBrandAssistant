using MathNet.Numerics.Distributions;

namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// What we would need to see to change our minds (slice 5 plan 4.6). Every figure is ours, and each search
/// assumes the quantity it watches only moves one way as channels are added.
/// </summary>
public static class ChangeOurMinds
{
    public const double TargetHalfWidth = 0.05;
    public const double ComparisonGap = 0.10;
    public const double ComparisonAlpha = 0.10;
    public const double ComparisonPower = 0.80;
    private const int SearchCap = 1_000_000;

    /// <summary>
    /// More channels, at the format's current raw rate, until its own Jeffreys range is within 5 points
    /// either way. Unpooled, so pooling can't make a format look settled. With no channels, the fallback
    /// rate (B0's) is used.
    /// </summary>
    public static int ChannelsToSettle(FormatCount count, double fallbackRate)
    {
        var rate = count.Channels > 0 ? count.Successes / (double)count.Channels : fallbackRate;
        return Smallest(m =>
        {
            var channels = count.Channels + m;
            return Jeffreys.Interval(rate * channels, channels).HalfWidth <= TargetHalfWidth;
        }, 0);
    }

    /// <summary>
    /// The fewest new channels in the named leader, all failing, after which the naming rule no longer holds:
    /// it beats every other format in fewer than bestFormatProbability of draws. The grid weights are held
    /// fixed. Null when the rule still holds at the search cap.
    /// </summary>
    public static int? FailuresToLoseName(B1Fit headline, int leader, double bestFormatProbability, int seed)
    {
        var count = headline.Counts[leader];
        bool Lost(int m) => headline.BeatsEveryOther(leader,
            headline.Redraw(leader, count with { Channels = count.Channels + m }, seed)) < bestFormatProbability;
        var cap = Math.Max(100, count.Channels * 20);
        return Lost(cap) ? Smallest(Lost, 1, cap) : null;
    }

    /// <summary>
    /// Channels per format that would let a comparison of two formats tell a 10-point gap from chance at
    /// B0's rate, with 80% power at the 10% level: the unpooled two-proportion formula. The test across all
    /// formats needs more.
    /// </summary>
    public static int ChannelsToCompareTwo(double b0Rate)
    {
        var p1 = Math.Clamp(b0Rate, 0.001, 0.999 - ComparisonGap);
        var p2 = p1 + ComparisonGap;
        var z = Normal.InvCDF(0, 1, 1 - (ComparisonAlpha / 2)) + Normal.InvCDF(0, 1, ComparisonPower);
        return (int)Math.Ceiling(z * z * ((p1 * (1 - p1)) + (p2 * (1 - p2))) / (ComparisonGap * ComparisonGap));
    }

    // Smallest m in [low, high] with done(m), assuming done never turns false again once true.
    private static int Smallest(Func<int, bool> done, int low, int high = SearchCap)
    {
        if (done(low))
        {
            return low;
        }

        var upper = low + 1;
        while (upper < high && !done(upper))
        {
            low = upper;
            upper = Math.Min(high, upper * 2);
        }

        while (upper - low > 1)
        {
            var mid = low + ((upper - low) / 2);
            (low, upper) = done(mid) ? (low, mid) : (mid, upper);
        }

        return upper;
    }
}
