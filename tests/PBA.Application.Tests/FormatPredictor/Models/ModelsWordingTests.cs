using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Models;

// The verdict sentences are what the owner acts on. Each must be true for the figures behind it: a loss is never
// worded as proof, and "did not beat B1" is never said of a model that did beat B1 (plan 5.3, Q39).
public class ModelsWordingTests
{
    [Fact]
    public void ModelA_Ships_SaysWeUseModelA()
    {
        Assert.Equal("Model A beat B1 and the format-only model. We use Model A.",
            ModelsWording.ModelA(ModelVerdictKind.Ships, null, 900, 400, aBeatB1: true, a0BeatB1: true));
    }

    [Fact]
    public void ModelA_LostToB1_SaysSoAndThatALossIsNotProof()
    {
        var sentence = ModelsWording.ModelA(ModelVerdictKind.DidNotBeat, "A did not beat B1", 900, 400, aBeatB1: false, a0BeatB1: false);

        Assert.StartsWith("Model A did not beat B1. We use B1. The condition that failed: A did not beat B1.", sentence);
        Assert.EndsWith(ModelsWording.MissNote, sentence);
    }

    [Fact]
    public void ModelA_BeatB1ButNotTheFormatOnlyModel_DoesNotClaimItLostToB1()
    {
        var sentence = ModelsWording.ModelA(ModelVerdictKind.DidNotBeat, "A did not beat A0", 900, 400, aBeatB1: true, a0BeatB1: false);

        Assert.StartsWith("Model A beat B1 but not the format-only model. We use B1.", sentence);
        Assert.DoesNotContain("did not beat B1", sentence);
    }

    [Fact]
    public void ModelA_FormatOnlyModelBeatB1_IsReportedAndB1StaysInUse()
    {
        var sentence = ModelsWording.ModelA(ModelVerdictKind.DidNotBeat, "A did not beat A0", 900, 400, aBeatB1: true, a0BeatB1: true);

        Assert.Contains("The format-only model beat B1, but it won on how it pools formats, so B1 stays in use.", sentence);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Verdicts_BelowTheMinimum_AreNotEnoughData(bool modelB)
    {
        var sentence = modelB
            ? ModelsWording.ModelB(ModelVerdictKind.NotEnoughData, null, 352, 400)
            : ModelsWording.ModelA(ModelVerdictKind.NotEnoughData, null, 352, 400, aBeatB1: false, a0BeatB1: false);

        Assert.Equal("Not enough data: 352 scored channels, 400 needed. B1 stays in use. Testing again needs more slots and a new plan.",
            sentence);
    }

    [Fact]
    public void ModelB_Lost_NamesTheConditionAndIsNotProof()
    {
        var sentence = ModelsWording.ModelB(ModelVerdictKind.DidNotBeat, "B did not beat A", 900, 400);

        Assert.StartsWith("Model B did not beat the models before it. The condition that failed: B did not beat A.", sentence);
        Assert.EndsWith(ModelsWording.MissNote, sentence);
    }

    // While test enrolment is open the scoring date is only the latest it can be: enrolment can close sooner.
    [Theory]
    [InlineData(false, "Scoring on 2028-03-01 at the latest.")]
    [InlineData(true, "Scoring on 2028-03-01.")]
    public void Frozen_ScoringDate_IsALatestDateOnlyWhileEnrolmentIsOpen(bool closed, string expectedEnd)
    {
        var sentence = ModelsWording.Frozen(new DateTimeOffset(2027, 6, 1, 3, 0, 0, TimeSpan.Zero), 10, 100,
            new DateTimeOffset(2028, 3, 1, 3, 0, 0, TimeSpan.Zero), closed);

        Assert.Equal($"Frozen on 2027-06-01. 10 of 100 test channels have finished. {expectedEnd}", sentence);
    }

    // A share just under the bar must not round up to it: "80% ... 80% needed" would read as a pass while blocked.
    [Fact]
    public void Waiting_LabelShareJustUnderTheBar_DoesNotRoundUpToIt()
    {
        var gate = new FreezeGate(FreezeBlock.TooFewLabels, 700, 40, 1000, 796, null, []);
        var m = new ModelsSettingsView(21, 30, 21, 3, 7, 600, 20, 0.8, 400, 0.005, 280, 7, 200, 7);

        var sentence = ModelsWording.Waiting(gate, m, 10_000);

        Assert.Equal("Blocked: 79.6% of training channels with an early video have a usable label; 80% needed.", sentence);
    }
}
