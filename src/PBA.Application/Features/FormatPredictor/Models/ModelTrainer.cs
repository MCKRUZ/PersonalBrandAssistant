using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// Fits B1, A0, A and B at each level on the training channels only (slice 7 plan 3.3). A level with fewer than
/// <paramref name="minSuccesses"/> training successes gets no model. B1 is slice 5's estimator refitted here, predicting
/// the posterior mean; a format with no training channel gets the overall rate.
/// </summary>
public static class ModelTrainer
{
    public static readonly FormatModelKind[] Kinds = [FormatModelKind.B1, FormatModelKind.A0, FormatModelKind.A, FormatModelKind.B];

    public static IReadOnlyList<FittedModel> Train(IReadOnlyList<TrainingChannel> channels, IReadOnlyList<Guid> formats,
        IReadOnlyList<long> levels, IReadOnlySet<string>? accepted, int minSuccesses)
    {
        var models = new List<FittedModel>();
        foreach (var level in levels)
        {
            var rows = channels.Where(c => c.Succeeded.ContainsKey(level)).ToList();
            if (rows.Count(c => c.Succeeded[level]) < minSuccesses)
            {
                continue;
            }
            models.AddRange(Kinds.Select(kind => Fit(kind, level, rows, formats, accepted)));
        }
        return models;
    }

    public static int Successes(IReadOnlyList<TrainingChannel> channels, long level) =>
        channels.Count(c => c.Succeeded.TryGetValue(level, out var s) && s);

    public static FittedModel Fit(FormatModelKind kind, long level, IReadOnlyList<TrainingChannel> rows,
        IReadOnlyList<Guid> formats, IReadOnlySet<string>? accepted)
    {
        var outcomes = rows.Select(c => c.Succeeded[level] ? 1.0 : 0.0).ToList();
        var model = kind == FormatModelKind.B1 ? FitB1(level, rows, outcomes, formats) : FitLogistic(kind, level, rows, outcomes, formats, accepted);
        return model with { FormatChannels = [.. formats.Select(f => rows.Count(c => c.A.FormatId == f))] };
    }

    private static FittedModel FitLogistic(FormatModelKind kind, long level, IReadOnlyList<TrainingChannel> rows, List<double> outcomes,
        IReadOnlyList<Guid> formats, IReadOnlySet<string>? accepted)
    {
        var raw = rows.Select(c => (Snapshot(c, kind).FormatId, FeatureSet.Raw(Snapshot(c, kind), kind, accepted))).ToList();
        var imputation = kind == FormatModelKind.A0 ? null : Imputation.Learn(raw);
        var shell = new FittedModel(kind, level, formats, null, null, null, imputation);
        var design = raw.Select(r => shell.Row(r.FormatId, r.Item2)).ToList();
        return shell with { Logistic = PenalisedLogistic.FitWithChosenPenalty(design, outcomes) };
    }

    public static SnapshotFeatures Snapshot(TrainingChannel c, FormatModelKind kind) => kind == FormatModelKind.B ? c.B : c.A;

    private static FittedModel FitB1(long level, IReadOnlyList<TrainingChannel> rows, List<double> outcomes,
        IReadOnlyList<Guid> formats)
    {
        var counts = formats.Select(f =>
        {
            var mine = rows.Select((c, i) => (c, i)).Where(x => x.c.A.FormatId == f).ToList();
            return new FormatCount(mine.Count(x => outcomes[x.i] == 1.0), mine.Count);
        }).ToList();
        var grid = BetaBinomialGrid.Fit([.. counts.Where(c => c.Channels > 0)]);
        return new FittedModel(FormatModelKind.B1, level, formats, [.. counts.Select(grid.PosteriorMean)],
            grid.PosteriorMean(new FormatCount(0, 0)), null, null);
    }
}
