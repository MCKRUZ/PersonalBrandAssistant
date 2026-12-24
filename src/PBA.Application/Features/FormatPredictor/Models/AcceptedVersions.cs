using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// Which labeller versions' labels a freeze uses (plan 5.1, Q41). Live: the versions that had passed their hand
/// check at the freeze, stored in the freeze row. Fixture: every version (the check gate reads NotOnRealData there),
/// shown as null, which means "accept all". An empty live set stays empty: no label is usable.
/// </summary>
public static class AcceptedVersions
{
    public static IReadOnlySet<string>? For(DataSource source, IReadOnlyList<string> stored) =>
        source == DataSource.Fixture ? null : stored.ToHashSet(StringComparer.Ordinal);

    public static async Task<IReadOnlyList<string>> PassedAsync(IAppDbContext db, DataSource source, CancellationToken ct) =>
        source == DataSource.Fixture
            ? []
            : await db.LabellerVersionRecords.AsNoTracking()
                .Where(r => r.Source == source && r.CheckGate == LabelCheckGate.Passed)
                .Select(r => r.LabellerVersion).OrderBy(v => v).ToListAsync(ct);
}
