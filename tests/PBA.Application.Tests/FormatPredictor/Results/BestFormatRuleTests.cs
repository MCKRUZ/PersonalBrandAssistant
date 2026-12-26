using PBA.Application.Features.FormatPredictor.Results.Statistics;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Results;

// The handoff: "If the evidence says no format is a good bet, report that. Do not produce a winner because I
// asked for one." Each condition of the naming rule is broken once here and must stop the name.
public class BestFormatRuleTests
{
    private const double Alpha = 0.10;
    private const double Probability = 0.90;
    private static readonly FormatCount[] ClearLead = [new(35, 100), new(10, 100), new(9, 100), new(11, 100)];
    private static readonly SpreadTestResult Detected = new(30, 0.01, 100, false);

    private static B1Fit Fit(FormatCount[] counts) => B1Estimator.Fit(counts, 4000, 17);

    [Fact]
    public void Decide_AllConditionsHold_NamesLeader()
    {
        var fit = Fit(ClearLead);

        var verdict = BestFormatRule.Decide(fit, fit, Detected, true, true, Alpha, Probability);

        Assert.True(verdict.Named);
        Assert.Equal(0, verdict.Leader);
        Assert.True(verdict.LeaderProbability >= Probability);
    }

    [Fact]
    public void Decide_NotHeadlineView_NamesNone()
    {
        var fit = Fit(ClearLead);

        Assert.Equal(NoBestFormatReason.NotHeadlineView, BestFormatRule.Decide(fit, fit, Detected, false, true, Alpha, Probability).Reason);
    }

    [Fact]
    public void Decide_NotDefaultEpoch_NamesNone()
    {
        var fit = Fit(ClearLead);

        Assert.Equal(NoBestFormatReason.NotDefaultEpoch, BestFormatRule.Decide(fit, fit, Detected, true, false, Alpha, Probability).Reason);
    }

    [Fact]
    public void Decide_SpreadTestSeesNoDifference_NamesNone()
    {
        var fit = Fit(ClearLead);
        var notDetected = new SpreadTestResult(1, 0.2, 100, false);

        Assert.Equal(NoBestFormatReason.NoDetectableDifference,
            BestFormatRule.Decide(fit, fit, notDetected, true, true, Alpha, Probability).Reason);
        Assert.Equal(NoBestFormatReason.NoDetectableDifference,
            BestFormatRule.Decide(fit, fit, new SpreadTestResult(0, 1, 0, true), true, true, Alpha, Probability).Reason);
    }

    // A small format with a wide range can beat the leader more often than the runner-up does, so the leader
    // must beat every other format, not just the runner-up by mean.
    [Fact]
    public void Decide_SmallWideFormatCanBeatLeader_NamesNone()
    {
        FormatCount[] counts = [new(30, 100), new(19, 100), new(10, 100), new(1, 7)];
        var fit = Fit(counts);

        var verdict = BestFormatRule.Decide(fit, fit, Detected, true, true, Alpha, Probability);

        Assert.Equal(0, verdict.Leader);
        Assert.True(fit.Mean(1) > fit.Mean(3), "format 1 is the runner-up by mean, the small one ranks below it");
        var beatsRunnerUp = Enumerable.Range(0, fit.Draws).Count(d => fit.Rate(d, 0) > fit.Rate(d, 1)) / (double)fit.Draws;
        Assert.True(beatsRunnerUp > Probability, "the leader clearly beats the runner-up");
        Assert.Equal(NoBestFormatReason.NotClearlyAhead, verdict.Reason);
    }

    // A format whose missing channels are left out can lead only because its low posters lost their results.
    [Fact]
    public void Decide_LeadGoneWhenMissingCountedAsFailures_NamesNone()
    {
        var headline = Fit(ClearLead);
        var worstCase = Fit([new(35, 300), new(10, 100), new(9, 100), new(11, 100)]);

        var verdict = BestFormatRule.Decide(headline, worstCase, Detected, true, true, Alpha, Probability);

        Assert.Equal(NoBestFormatReason.WinsOnlyOnMissingResults, verdict.Reason);
        Assert.True(verdict.LeaderProbability >= Probability);
    }

    [Fact]
    public void Decide_OneFormat_NamesNone()
    {
        var fit = Fit([new(5, 50)]);

        Assert.Equal(NoBestFormatReason.TooFewFormats, BestFormatRule.Decide(fit, fit, Detected, true, true, Alpha, Probability).Reason);
    }

    [Fact]
    public void NoGoodBet_OnlyWhenEveryUpperBoundIsBelowThreshold()
    {
        Assert.True(BestFormatRule.NoGoodBet([new(0.02, 0, 0.05), new(0.04, 0.01, 0.09)], 0.10));
        Assert.False(BestFormatRule.NoGoodBet([new(0.02, 0, 0.05), new(0.06, 0.02, 0.11)], 0.10));
        Assert.False(BestFormatRule.NoGoodBet([], 0.10));
    }
}
