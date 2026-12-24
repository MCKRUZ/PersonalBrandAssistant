using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>A frozen model version, read back.</summary>
public sealed record LoadedVersion(FormatModelVersion Row, FittedModel Model);

/// <summary>A source's one freeze (Q38), with its settings, accepted labeller versions and models.</summary>
public sealed record LoadedFreeze(
    FormatModelFreeze Row, FrozenSettings Settings, IReadOnlySet<string>? Accepted, IReadOnlyList<LoadedVersion> Versions)
{
    public IReadOnlyList<LoadedVersion> At(long level) => [.. Versions.Where(v => v.Row.Level == level)];
}

public static class FreezeStore
{
    public static async Task<LoadedFreeze?> LoadAsync(IAppDbContext db, DataSource source, CancellationToken ct)
    {
        var row = await db.FormatModelFreezes.AsNoTracking().SingleOrDefaultAsync(f => f.Source == source, ct);
        if (row is null)
        {
            return null;
        }
        var versions = await db.FormatModelVersions.AsNoTracking().Where(v => v.FreezeId == row.Id)
            .OrderBy(v => v.Level).ThenBy(v => v.Kind).ToListAsync(ct);
        return new LoadedFreeze(row, ModelJson.Read<FrozenSettings>(row.OutcomeSettingsJson),
            AcceptedVersions.For(source, row.AcceptedLabellerVersions),
            [.. versions.Select(v => new LoadedVersion(v, ModelJson.Read<FittedModel>(v.ModelJson)))]);
    }
}
