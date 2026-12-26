using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>What one freeze attempt found.</summary>
public sealed record FreezeAttempt(FreezeGate Gate, Guid? FreezeId);

/// <summary>
/// Freezes B1, A0, A and B at each level once gates 1 and 2 hold (slice 7 plan 5.1), and only once per source
/// (Q38; a unique index backs this). Settings, accepted labeller versions, formats and slot count are stored with it.
/// </summary>
public static class Freezer
{
    public static async Task<FreezeAttempt?> TryFreezeAsync(IAppDbContext db, DataSource source, FrozenSettings f,
        string labellerVersion, int slotsPerFormat, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.FormatModelFreezes.AnyAsync(x => x.Source == source, ct))
        {
            return null;
        }
        var passed = await AcceptedVersions.PassedAsync(db, source, ct);
        var accepted = AcceptedVersions.For(source, passed);
        var cohort = await ModelCohortLoader.LoadAsync(db, source, f, labellerVersion, now, ct);
        var gate = FreezeSelection.Evaluate(cohort, f, accepted, now);
        if (gate.Block != FreezeBlock.None)
        {
            return new FreezeAttempt(gate, null);
        }
        var models = Fit(gate.Training, cohort.FormatIds, f, accepted);
        var freeze = Row(source, f, passed, cohort.ActiveFormatIds, slotsPerFormat, gate, now);
        db.FormatModelFreezes.Add(freeze);
        foreach (var m in models)
        {
            db.FormatModelVersions.Add(Version(freeze, m, gate.Training, f, now));
        }
        await db.SaveChangesAsync(ct);
        return new FreezeAttempt(gate, freeze.Id);
    }

    /// <summary>The four kinds at each level with enough successes, and the owner table on Model A at the headline level.</summary>
    public static IReadOnlyList<FittedModel> Fit(IReadOnlyList<TrainingChannel> training, IReadOnlyList<Guid> formats,
        FrozenSettings f, IReadOnlySet<string>? accepted)
    {
        var models = ModelTrainer.Train(training, formats, f.Levels, accepted, f.Models.MinTrainingSuccesses);
        var rows = training.Where(c => c.Succeeded.ContainsKey(f.HeadlineLevel)).ToList();
        return [.. models.Select(m => m.Kind == FormatModelKind.A && m.Level == f.HeadlineLevel
            ? m with { Owner = OwnerTable.Build(m, rows, accepted, f.Models.Refits, f.Models.Seed) }
            : m)];
    }

    private static FormatModelFreeze Row(DataSource source, FrozenSettings f, IReadOnlyList<string> passed,
        IReadOnlyList<Guid> formats, int slots, FreezeGate gate, DateTimeOffset now)
    {
        var json = ModelJson.Write(f);
        return new FormatModelFreeze
        {
            Id = Guid.NewGuid(), FrozenAt = now, OutcomeSettingsJson = json, OutcomeSettingsHash = ModelJson.Hash(json),
            RangeTail = f.Models.RangeTail, AcceptedLabellerVersions = passed, FormatIds = formats, SlotsPerFormat = slots,
            TestCloseBy = now.AddDays(f.Models.TestCloseDays), GraceDays = f.Models.GraceDays,
            TrainingChannels = gate.TrainingChannels, Epoch = gate.Epoch, Source = source,
        };
    }

    private static FormatModelVersion Version(FormatModelFreeze freeze, FittedModel m, IReadOnlyList<TrainingChannel> training,
        FrozenSettings f, DateTimeOffset now)
    {
        var rows = training.Where(c => c.Succeeded.ContainsKey(m.Level)).ToList();
        return new FormatModelVersion
        {
            Id = Guid.NewGuid(), FreezeId = freeze.Id, Kind = m.Kind, Level = m.Level, TrainingChannels = rows.Count,
            TrainingSuccesses = ModelTrainer.Successes(rows, m.Level), FeatureSetVersion = f.FeatureSetVersion,
            Seed = f.Models.Seed, Penalty = m.Logistic?.Penalty, ModelJson = ModelJson.Write(m), CreatedAt = now,
            Source = freeze.Source,
        };
    }
}
