using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Results;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.Models.ModelTestData;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>Slice 7 plan 5.1: the training set and gates 1 and 2 at the freeze time T.</summary>
public class FreezeSelectionTests
{
    private static readonly DateTimeOffset T = T0.AddDays(200);

    private static ModelCohort Cohort(params ModelChannel[] channels) => new([F1, F2], [F1, F2], channels);

    private static ModelChannel[] Due(int n, ChannelOutcome outcome = ChannelOutcome.Success, SnapshotFeatures? f = null) =>
        [.. Enumerable.Range(0, n).Select(i => Channel(T0.AddDays(i), outcome, features: f))];

    [Fact]
    public void Evaluate_ResultNotYetDue_IsNeverTraining_EvenIfAlreadyDecided()
    {
        // Enrolled 77 days before T: its result is due a day after T, though the outcome rule already reports one.
        var early = Channel(T.AddDays(-77), ChannelOutcome.Success);

        var gate = FreezeSelection.Evaluate(Cohort([.. Due(4), early]), Settings(), null, T);

        Assert.Equal(4, gate.TrainingChannels);
        Assert.DoesNotContain(gate.Training, t => t.ChannelId == early.Id);
    }

    [Fact]
    public void Evaluate_LeavesOutUncountedResults_MissingRecords_AndOtherEpochs()
    {
        var epochs = new[] { new DateOnly(2026, 3, 1) };
        var current = new DateOnly(2026, 3, 1);
        var kept = Due(4).Select(c => c with { Results = c.Results.ToDictionary(kv => kv.Key, kv => kv.Value with { Epoch = current }) });
        var others = new[]
        {
            Channel(T0, ChannelOutcome.Missing, epoch: current),
            Channel(T0, ChannelOutcome.Success, epoch: current, snapshots: false),
            Channel(T0, ChannelOutcome.Success, epoch: null),
        };

        var gate = FreezeSelection.Evaluate(Cohort([.. kept, .. others]), Settings(epochs: epochs), null, T);

        Assert.Equal((4, FreezeBlock.None, current), (gate.TrainingChannels, gate.Block, gate.Epoch!.Value));
    }

    [Fact]
    public void Evaluate_GateOneShort_WaitsBeforeLookingAtLabels()
    {
        Assert.Equal(FreezeBlock.TooFewChannels, FreezeSelection.Evaluate(Cohort(Due(3)), Settings(), new HashSet<string>(), T).Block);
        Assert.Equal(FreezeBlock.TooFewSuccesses,
            FreezeSelection.Evaluate(Cohort(Due(4, ChannelOutcome.Failure)), Settings(), new HashSet<string>(), T).Block);
    }

    [Fact]
    public void Evaluate_LiveWithNoPassedVersion_IsBlocked_FixtureIsExempt()
    {
        var cohort = Cohort(Due(4));

        Assert.Equal(FreezeBlock.TooFewLabels, FreezeSelection.Evaluate(cohort, Settings(), new HashSet<string>(), T).Block);
        Assert.Equal(FreezeBlock.None, FreezeSelection.Evaluate(cohort, Settings(), null, T).Block);
    }

    [Fact]
    public void Evaluate_LiveWithNoEarlyVideoAtAll_IsBlocked()
    {
        var gate = FreezeSelection.Evaluate(Cohort(Due(4, f: Record(F1))), Settings(), new HashSet<string> { "v1" }, T);

        Assert.Equal((FreezeBlock.TooFewLabels, 0, (double?)null), (gate.Block, gate.WithEarlyVideo, gate.LabelShare));
    }

    [Theory]
    [InlineData(3, FreezeBlock.TooFewLabels)] // 3 of 5 = 60%
    [InlineData(4, FreezeBlock.None)]         // 4 of 5 = 80%
    public void Evaluate_NeedsEightyPercentUsableLabelsFromAcceptedVersions(int usable, FreezeBlock expected)
    {
        var good = Due(usable, f: Record(F1, 3, Video(version: "v1")));
        var bad = Due(5 - usable, f: Record(F1, 3, Video(version: "v0")));

        var gate = FreezeSelection.Evaluate(Cohort([.. good, .. bad]), Settings(), new HashSet<string> { "v1" }, T);

        Assert.Equal((expected, usable, 5), (gate.Block, gate.WithUsableLabel, gate.WithEarlyVideo));
    }
}
