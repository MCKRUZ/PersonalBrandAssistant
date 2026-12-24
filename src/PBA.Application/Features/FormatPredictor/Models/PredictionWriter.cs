using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>One prediction to save.</summary>
public sealed record DuePrediction(Guid VersionId, Guid ChannelId, Guid SnapshotId, double Probability);

/// <summary>
/// Saves one prediction per frozen version and test channel (plan 5.2), from the channel's A record (B1, A0, A) or B
/// record (B), and only before the channel's result is due, judged by the app's clock. Never edited once saved.
/// </summary>
public static class PredictionWriter
{
    public static async Task<int> WriteDueAsync(IAppDbContext db, LoadedFreeze freeze, IReadOnlyList<ModelChannel> members,
        DateTimeOffset now, CancellationToken ct)
    {
        var versionIds = freeze.Versions.Select(v => v.Row.Id).ToList();
        var done = (await db.FormatPredictions.AsNoTracking().Where(p => versionIds.Contains(p.VersionId))
            .Select(p => new { p.VersionId, p.CohortChannelId }).ToListAsync(ct))
            .Select(p => (p.VersionId, p.CohortChannelId)).ToHashSet();
        var due = Due(freeze, members, done, now);
        foreach (var p in due)
        {
            db.FormatPredictions.Add(new FormatPrediction
            {
                Id = Guid.NewGuid(), VersionId = p.VersionId, CohortChannelId = p.ChannelId, SnapshotId = p.SnapshotId,
                Probability = p.Probability, Source = freeze.Row.Source,
            });
        }
        await db.SaveChangesAsync(ct);
        return due.Count;
    }

    public static IReadOnlyList<DuePrediction> Due(LoadedFreeze freeze, IReadOnlyList<ModelChannel> members,
        IReadOnlySet<(Guid VersionId, Guid ChannelId)> done, DateTimeOffset now) =>
    [
        .. from c in members
           where now < c.ResultDueAt(freeze.Settings.Outcome)
           from v in freeze.Versions
           let snapshot = c.SnapshotFor(v.Row.Kind)
           where snapshot is not null && !done.Contains((v.Row.Id, c.Id))
           select new DuePrediction(v.Row.Id, c.Id, snapshot.Id, v.Model.Predict(snapshot.Features, freeze.Accepted)),
    ];
}
