using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Owner;

// Slice 8 plan, Q48: every owner prediction gets one ending from the study's own outcome, and none is dropped. A result
// that can still settle waits; one overdue past the grace period becomes missing readings rather than waiting forever.
public class OwnerScoreRuleTests
{
    private static readonly DateTimeOffset GraceEnds = new(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);

    private static ChannelResult Result(ChannelOutcome outcome, int windowVideos = 4, bool quitter = false) =>
        new(outcome, quitter, windowVideos, 0, 0, null, ChannelLength.Long, false, false);

    [Theory]
    [InlineData(ChannelOutcome.Success, 4, OwnerEnding.Success)]
    [InlineData(ChannelOutcome.Failure, 4, OwnerEnding.Failure)]
    [InlineData(ChannelOutcome.Failure, 0, OwnerEnding.NeverStarted)]
    [InlineData(ChannelOutcome.Missing, 4, OwnerEnding.MissingReadings)]
    [InlineData(ChannelOutcome.PoorlyWatched, 4, OwnerEnding.PoorlyWatched)]
    [InlineData(ChannelOutcome.CrossedViewCountChange, 4, OwnerEnding.CrossedViewCountChange)]
    public void Ending_SettledOutcome_NamesIt(ChannelOutcome outcome, int windowVideos, OwnerEnding expected) =>
        Assert.Equal(expected, OwnerScoreRule.Ending(Result(outcome, windowVideos), GraceEnds, GraceEnds.AddDays(-30)));

    [Fact]
    public void Ending_StillRunning_Waits_EvenPastTheGracePeriod() =>
        Assert.Null(OwnerScoreRule.Ending(Result(ChannelOutcome.StillRunning), GraceEnds, GraceEnds.AddDays(30)));

    [Fact]
    public void Ending_OverdueInsideGrace_Waits() =>
        Assert.Null(OwnerScoreRule.Ending(Result(ChannelOutcome.Overdue), GraceEnds, GraceEnds.AddTicks(-1)));

    [Fact]
    public void Ending_OverdueAtGraceEnd_IsMissingReadings() =>
        Assert.Equal(OwnerEnding.MissingReadings, OwnerScoreRule.Ending(Result(ChannelOutcome.Overdue), GraceEnds, GraceEnds));

    [Fact]
    public void Ending_EveryOutcome_IsHandled()
    {
        foreach (var outcome in Enum.GetValues<ChannelOutcome>())
        {
            var ending = OwnerScoreRule.Ending(Result(outcome), GraceEnds, GraceEnds.AddDays(1));
            Assert.True(ending is not null || outcome == ChannelOutcome.StillRunning, outcome.ToString());
        }
    }

    [Theory]
    [InlineData(OwnerEnding.Success, 0.2, true, 0.64)]
    [InlineData(OwnerEnding.Failure, 0.2, false, 0.04)]
    [InlineData(OwnerEnding.NeverStarted, 0.3, false, 0.09)]
    public void Score_ScoredEnding_GivesBrier_AndWorstCaseEqualsIt(OwnerEnding ending, double p, bool reached, double brier)
    {
        var (gotReached, gotBrier, worst) = OwnerScoreRule.Score(p, ending);

        Assert.Equal(reached, gotReached);
        Assert.Equal(brier, gotBrier!.Value, 10);
        Assert.Equal(brier, worst, 10);
    }

    // The worst case counts an unscorable ending as a failure (Q48), so a high prediction can't hide behind "no data".
    [Theory]
    [InlineData(OwnerEnding.MissingReadings)]
    [InlineData(OwnerEnding.PoorlyWatched)]
    [InlineData(OwnerEnding.CrossedViewCountChange)]
    public void Score_UnscorableEnding_HasNoBrier_AndWorstCaseCountsAFailure(OwnerEnding ending)
    {
        var (reached, brier, worst) = OwnerScoreRule.Score(0.7, ending);

        Assert.Null(reached);
        Assert.Null(brier);
        Assert.Equal(0.49, worst, 10);
    }
}
