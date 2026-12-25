using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>A stored feature record, read back.</summary>
public sealed record StoredSnapshot(Guid Id, SnapshotFeatures Features);

/// <summary>An enrolled channel as slice 7 sees it: its result at each level and its two feature records.</summary>
public sealed record ModelChannel(
    Guid Id, Guid FormatId, DateTimeOffset EnrolledAt, IReadOnlyDictionary<long, ChannelResult> Results,
    StoredSnapshot? A, StoredSnapshot? B)
{
    public DateTimeOffset ResultDueAt(OutcomeSettings o) => EnrolledAt.AddDays(o.ResultDueDays);

    public StoredSnapshot? SnapshotFor(FormatModelKind kind) => kind == FormatModelKind.B ? B : A;
}

/// <summary>Every enrolled channel of one source, in enrolment order, plus the format lists.</summary>
public sealed record ModelCohort(IReadOnlyList<Guid> FormatIds, IReadOnlyList<Guid> ActiveFormatIds, IReadOnlyList<ModelChannel> Channels);

/// <summary>Reads the cohort through slice 5's loader and outcome rule, so results mean the same as on the results page.</summary>
public static class ModelCohortLoader
{
    public static async Task<ModelCohort> LoadAsync(IAppDbContext db, DataSource source, FrozenSettings f, string labellerVersion,
        DateTimeOffset at, CancellationToken ct)
    {
        var cohort = await ResultsLoader.LoadAsync(db, source, f.Outcome.ReadingDay, labellerVersion, ct);
        var enrolled = cohort.Channels.Where(c => c.EnrolledAt is not null)
            .OrderBy(c => c.EnrolledAt).ThenBy(c => c.Id).ToList();
        var judged = f.Levels.ToDictionary(l => l,
            l => CohortJudge.Judge(enrolled, f.At(l), at).ToDictionary(j => j.Channel.Id, j => j.Result!));
        var snapshots = (await db.ModelFeatureSnapshots.AsNoTracking().Where(s => s.Source == source).ToListAsync(ct))
            .ToDictionary(s => (s.CohortChannelId, s.Model), s => new StoredSnapshot(s.Id, ModelJson.Read<SnapshotFeatures>(s.FeaturesJson)));
        var channels = enrolled.Select(c => new ModelChannel(c.Id, c.FormatId, c.EnrolledAt!.Value,
            f.Levels.ToDictionary(l => l, l => judged[l][c.Id]),
            snapshots.GetValueOrDefault((c.Id, FormatModelKind.A)), snapshots.GetValueOrDefault((c.Id, FormatModelKind.B)))).ToList();
        return new ModelCohort([.. cohort.Formats.Select(x => x.Id)], [.. cohort.Formats.Where(x => x.IsActive).Select(x => x.Id)],
            channels);
    }
}
