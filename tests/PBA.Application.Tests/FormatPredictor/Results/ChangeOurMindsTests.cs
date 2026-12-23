using MathNet.Numerics.Distributions;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Results;

// "What we would need to see to change our minds." Each figure must answer the question it claims to.
public class ChangeOurMindsTests
{
    [Fact]
    public void ChannelsToSettle_IsWhereTheOwnRangeFirstReachesFivePoints()
    {
        var count = new FormatCount(5, 50);

        var more = ChangeOurMinds.ChannelsToSettle(count, 0.5);

        Assert.True(Jeffreys.Interval(0.1 * (50 + more), 50 + more).HalfWidth <= 0.05);
        Assert.True(Jeffreys.Interval(0.1 * (49 + more), 49 + more).HalfWidth > 0.05);
        Assert.InRange(more, 40, 60);
    }

    [Fact]
    public void ChannelsToSettle_AlreadySettled_Zero_NoChannels_UsesFallback()
    {
        Assert.Equal(0, ChangeOurMinds.ChannelsToSettle(new FormatCount(100, 1000), 0.5));
        // The same 10% rate, started from 10 channels or from none, settles at the same total.
        Assert.Equal(ChangeOurMinds.ChannelsToSettle(new FormatCount(1, 10), 0.5) + 10,
            ChangeOurMinds.ChannelsToSettle(new FormatCount(0, 0), 0.1));
    }

    // The leader stops being named well before its mean drops below the runner-up's, so the figure shown is
    // where the naming rule stops holding.
    [Fact]
    public void FailuresToLoseName_IsWhereNamingRuleStopsHolding()
    {
        FormatCount[] counts = [new(35, 100), new(10, 100), new(9, 100), new(11, 100)];
        var fit = B1Estimator.Fit(counts, 4000, 21);

        var failures = ChangeOurMinds.FailuresToLoseName(fit, 0, 0.9, seed: 5);

        Assert.NotNull(failures);
        var m = failures.Value;
        Assert.True(fit.BeatsEveryOther(0, fit.Redraw(0, new FormatCount(35, 100 + m), 5)) < 0.9);
        Assert.True(fit.BeatsEveryOther(0, fit.Redraw(0, new FormatCount(35, 100 + m - 1), 5)) >= 0.9);
        var meanAtLoss = fit.Redraw(0, new FormatCount(35, 100 + m), 5).Average();
        Assert.True(meanAtLoss > fit.Mean(3), "the name goes while the leader's mean is still ahead");
    }

    [Fact]
    public void ChannelsToCompareTwo_MatchesSimulatedPowerWithin25Percent()
    {
        const double rate = 0.10;
        var n = ChangeOurMinds.ChannelsToCompareTwo(rate);

        Assert.True(Power((int)(n * 0.75), rate) < 0.80, "too few channels should miss 80% power");
        Assert.True(Power((int)(n * 1.25), rate) > 0.80, "enough channels should pass 80% power");
    }

    // The unpooled two-proportion z test at the 10% level, rates rate and rate + 0.10, simulated.
    private static double Power(int n, double rate)
    {
        var random = new Random(3);
        var z = Normal.InvCDF(0, 1, 0.95);
        var hits = 0;
        const int reps = 4000;
        for (var i = 0; i < reps; i++)
        {
            var p1 = Binomial.Sample(random, rate, n) / (double)n;
            var p2 = Binomial.Sample(random, rate + 0.10, n) / (double)n;
            var se = Math.Sqrt(((p1 * (1 - p1)) + (p2 * (1 - p2))) / n);
            hits += se > 0 && Math.Abs(p2 - p1) / se > z ? 1 : 0;
        }

        return hits / (double)reps;
    }
}
