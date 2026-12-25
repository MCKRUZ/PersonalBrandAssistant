using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>A verdict worked out but not yet saved.</summary>
public sealed record VerdictDraft(ShipRule.Decision Decision, VerdictFigures Figures, IReadOnlyList<ScoredChannel> HeadlineScored);

/// <summary>
/// Scores a freeze once (slice 7 plan 5.3, 5.4). Scored: a counted result under the freeze's own outcome settings, in
/// the training epoch, with every frozen model's prediction saved. Missing, overdue and still-running results are left
/// out and counted, and fail in the worst case; poorly watched, crossed and later-epoch results are left out and counted.
/// </summary>
public static class FreezeScorer
{
    private sealed record Sorted(List<ScoredChannel> Scored, List<ScoredChannel> WorstCase, int MissingResult, int PoorlyWatched,
        int Crossed, int LaterEpoch, int MissingPrediction);

    public static VerdictDraft Score(LoadedFreeze freeze, IReadOnlyList<ModelChannel> members,
        IReadOnlyDictionary<(Guid VersionId, Guid ChannelId), double> predictions)
    {
        var f = freeze.Settings;
        var levels = freeze.Versions.Select(v => v.Row.Level).Distinct().Order().ToList();
        var sorted = levels.ToDictionary(l => l, l => Sort(freeze, members, predictions, l));
        var figures = levels.Select(l => ModelScoring.Score(l, sorted[l].Scored, sorted[l].WorstCase, freeze.Row.RangeTail,
            f.Models.Seed)).ToList();
        var headline = sorted.GetValueOrDefault(f.HeadlineLevel) ?? new Sorted([], [], 0, 0, 0, 0, 0);
        var headlineGains = figures.FirstOrDefault(x => x.Level == f.HeadlineLevel)?.Gains ?? [];
        var decision = ShipRule.Decide(headlineGains, headline.Scored.Count, f.Models.MinScoredChannels);
        var counts = new VerdictCounts(members.Count, headline.Scored.Count, headline.MissingResult, headline.PoorlyWatched,
            headline.Crossed, headline.LaterEpoch, headline.MissingPrediction, LabelsLeftOut(members, freeze.Accepted),
            f.Models.MinScoredChannels);
        return new VerdictDraft(decision,
            new VerdictFigures(f.HeadlineLevel, freeze.Row.RangeTail, figures, decision.AFailed, decision.BFailed, counts,
                f.Outcome.ViewCountEpochs),
            headline.Scored);
    }

    private static Sorted Sort(LoadedFreeze freeze, IReadOnlyList<ModelChannel> members,
        IReadOnlyDictionary<(Guid, Guid), double> predictions, long level)
    {
        var s = new Sorted([], [], 0, 0, 0, 0, 0);
        var versions = freeze.At(level);
        foreach (var c in members)
        {
            var r = c.Results[level];
            var preds = PredictionsFor(versions, c.Id, predictions);
            var shorts = FeatureSet.ShortsShare(c.A?.Features.Videos ?? []);
            s = r.Outcome switch
            {
                ChannelOutcome.Success or ChannelOutcome.Failure when r.Epoch != freeze.Row.Epoch => s with { LaterEpoch = s.LaterEpoch + 1 },
                ChannelOutcome.Success or ChannelOutcome.Failure when preds is null => s with { MissingPrediction = s.MissingPrediction + 1 },
                ChannelOutcome.Success or ChannelOutcome.Failure => Add(s, new ScoredChannel(c.Id, r.Outcome == ChannelOutcome.Success, shorts, preds!)),
                ChannelOutcome.Missing or ChannelOutcome.Overdue or ChannelOutcome.StillRunning => MissingResult(s, c.Id, shorts, preds),
                ChannelOutcome.PoorlyWatched => s with { PoorlyWatched = s.PoorlyWatched + 1 },
                ChannelOutcome.CrossedViewCountChange => s with { Crossed = s.Crossed + 1 },
                _ => throw new InvalidOperationException($"Unhandled outcome {r.Outcome}."),
            };
        }
        return s;
    }

    private static Sorted Add(Sorted s, ScoredChannel c)
    {
        s.Scored.Add(c);
        s.WorstCase.Add(c);
        return s;
    }

    private static Sorted MissingResult(Sorted s, Guid id, double? shorts, IReadOnlyDictionary<FormatModelKind, double>? preds)
    {
        if (preds is not null)
        {
            s.WorstCase.Add(new ScoredChannel(id, false, shorts, preds));
        }
        return s with { MissingResult = s.MissingResult + 1 };
    }

    private static IReadOnlyDictionary<FormatModelKind, double>? PredictionsFor(IReadOnlyList<LoadedVersion> versions, Guid channelId,
        IReadOnlyDictionary<(Guid, Guid), double> predictions)
    {
        var found = new Dictionary<FormatModelKind, double>();
        foreach (var v in versions)
        {
            if (!predictions.TryGetValue((v.Row.Id, channelId), out var p))
            {
                return null;
            }
            found[v.Row.Kind] = p;
        }
        return found;
    }

    /// <summary>Labels in the test channels' A records from labeller versions the freeze didn't accept.</summary>
    private static int LabelsLeftOut(IReadOnlyList<ModelChannel> members, IReadOnlySet<string>? accepted) =>
        accepted is null ? 0 : members.Sum(c => c.A?.Features.Videos.Sum(v => v.Labels.Count(l => !accepted.Contains(l.LabellerVersion))) ?? 0);
}
