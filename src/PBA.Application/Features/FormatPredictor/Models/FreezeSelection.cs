using PBA.Application.Features.FormatPredictor.Results;
using PBA.Application.Features.FormatPredictor.Tracking;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>Why a freeze can't happen yet (plan 5.1). Gate 1 failing is waiting; gate 2 failing is blocked.</summary>
public enum FreezeBlock
{
    None,
    TooFewChannels,
    TooFewSuccesses,
    TooFewLabels,
}

/// <summary>Gates 1 and 2 at time T, with the training channels they counted.</summary>
public sealed record FreezeGate(
    FreezeBlock Block, int TrainingChannels, int Successes, int WithEarlyVideo, int WithUsableLabel, DateOnly? Epoch,
    IReadOnlyList<TrainingChannel> Training)
{
    public double? LabelShare => WithEarlyVideo == 0 ? null : (double)WithUsableLabel / WithEarlyVideo;
}

/// <summary>
/// Picks the training channels at T (plan 5.1, 3.3): result due by T and counted (a success or a failure, quitters
/// failing), both feature records written, in T's view-count epoch; enrolment order. Split on due time, never on
/// whether a result exists, so no channel decided early slips in.
/// </summary>
public static class FreezeSelection
{
    public static FreezeGate Evaluate(ModelCohort cohort, FrozenSettings f, IReadOnlySet<string>? accepted, DateTimeOffset at)
    {
        var epoch = ViewCountEpoch.Classify(at, 0, f.Outcome.ViewCountEpochs).EpochStartedOn;
        var headline = f.HeadlineLevel;
        var training = cohort.Channels
            .Where(c => c.ResultDueAt(f.Outcome) <= at && c.A is not null && c.B is not null
                && Counted(c.Results[headline]) && c.Results[headline].Epoch == epoch)
            .Select(c => new TrainingChannel(c.Id, c.A!.Features, c.B!.Features, Succeeded(c)))
            .ToList();
        var successes = ModelTrainer.Successes(training, headline);
        var withEarly = training.Count(t => t.A.Videos.Count > 0);
        var usable = training.Count(t => FeatureSet.HasUsableLabel(t.A, accepted));
        var m = f.Models;
        var block = training.Count < m.MinTrainingChannels ? FreezeBlock.TooFewChannels
            : successes < m.MinTrainingSuccesses ? FreezeBlock.TooFewSuccesses
            : accepted is not null && (usable == 0 || usable < m.LabelShareRequired * withEarly) ? FreezeBlock.TooFewLabels
            : FreezeBlock.None;
        return new FreezeGate(block, training.Count, successes, withEarly, usable, epoch, training);
    }

    public static bool Counted(ChannelResult r) => r.Outcome is ChannelOutcome.Success or ChannelOutcome.Failure;

    private static IReadOnlyDictionary<long, bool> Succeeded(ModelChannel c) =>
        c.Results.Where(kv => Counted(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value.Outcome == ChannelOutcome.Success);
}
