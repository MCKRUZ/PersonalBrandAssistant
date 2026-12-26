using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>How a modelling run ended. None fails a quota day (Q26); the step makes no YouTube calls.</summary>
public static class ModellingEndings
{
    public const string Finished = CollectorStepEndings.Finished;
    public const string NothingToDo = "NothingToDo";
    /// <summary>Gate 1 holds and gate 2 (usable labels) doesn't.</summary>
    public const string Blocked = "Blocked";
    /// <summary>A live source without DerivedMetricsApproved: nothing is read or written.</summary>
    public const string NotApproved = "NotApproved";
}

public sealed record ModellingReport(string Ending, int Snapshots, int Predictions, bool Froze, bool Scored, FreezeGate? Gate);

/// <summary>
/// One modelling run (slice 7 plan 5): write the feature records whose wait ended, freeze once the gates hold, then
/// save the due predictions and score once the scoring moment passes. After the freeze everything reads the frozen
/// settings, never the live ones.
/// </summary>
public static class ModellingRunner
{
    public static async Task<ModellingReport> RunAsync(IAppDbContext db, FormatPredictorSettingsView s, DateTimeOffset now,
        CancellationToken ct)
    {
        var source = (DataSource)s.Source;
        if (source != DataSource.Fixture && !s.DerivedMetricsApproved)
        {
            return new ModellingReport(ModellingEndings.NotApproved, 0, 0, false, false, null);
        }
        var freeze = await FreezeStore.LoadAsync(db, source, s.Tracking.ViewCountEpochs, ct);
        var snapshots = await SnapshotWriter.WriteDueAsync(db, source, freeze?.Settings.Snapshots ?? SnapshotRules.From(s.Models, s.Tracking),
            now, ct);
        if (freeze is null)
        {
            var attempt = await Freezer.TryFreezeAsync(db, source, FrozenSettings.From(s), s.Labelling.LabellerVersion, s.StratumTarget,
                now, ct);
            if (attempt?.FreezeId is null)
            {
                var ending = attempt?.Gate.Block == FreezeBlock.TooFewLabels ? ModellingEndings.Blocked
                    : snapshots > 0 ? ModellingEndings.Finished : ModellingEndings.NothingToDo;
                return new ModellingReport(ending, snapshots, 0, false, false, attempt?.Gate);
            }
            freeze = await FreezeStore.LoadAsync(db, source, s.Tracking.ViewCountEpochs, ct)
                ?? throw new InvalidOperationException("The freeze just saved could not be read back.");
            var (made, scoredNow) = await RunTestAsync(db, freeze, s.Labelling.LabellerVersion, now, ct);
            return new ModellingReport(ModellingEndings.Finished, snapshots, made, true, scoredNow, attempt.Gate);
        }
        var (predictions, scored) = await RunTestAsync(db, freeze, s.Labelling.LabellerVersion, now, ct);
        var worked = snapshots > 0 || predictions > 0 || scored;
        return new ModellingReport(worked ? ModellingEndings.Finished : ModellingEndings.NothingToDo, snapshots, predictions, false,
            scored, null);
    }

    private static async Task<(int Predictions, bool Scored)> RunTestAsync(IAppDbContext db, LoadedFreeze freeze,
        string labellerVersion, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.FormatModelVerdicts.AnyAsync(v => v.FreezeId == freeze.Row.Id, ct))
        {
            return (0, false);
        }
        var cohort = await ModelCohortLoader.LoadAsync(db, freeze.Row.Source, freeze.Settings, labellerVersion, now, ct);
        var window = TestSet.Window(freeze.Row, freeze.Settings, cohort.Channels);
        var members = TestSet.Members(freeze.Row, freeze.Settings, cohort.Channels, window);
        // The frozen models read columns in their feature set's order; a different one would mispredict silently.
        // Scoring reads only stored probabilities, so it goes ahead once no prediction is still due.
        var sameFeatures = freeze.Settings.FeatureSetVersion == FeatureSet.Version;
        if (!sameFeatures && members.Any(c => now < c.ResultDueAt(freeze.Settings.Outcome)))
        {
            throw new InvalidOperationException($"The freeze was fitted with feature set {freeze.Settings.FeatureSetVersion} "
                + $"but the code builds {FeatureSet.Version}; its models can't predict until the code matches.");
        }
        var made = sameFeatures ? await PredictionWriter.WriteDueAsync(db, freeze, members, now, ct) : 0;
        if (!window.ScoreDueBy(now))
        {
            return (made, false);
        }
        var predictions = await VerdictWriter.PredictionsAsync(db, freeze, ct);
        var draft = FreezeScorer.Score(freeze, members, predictions);
        await VerdictWriter.WriteAsync(db, freeze, window, members.Count, draft, now, ct);
        return (made, true);
    }
}
