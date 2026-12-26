using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// Writes the feature records whose wait has ended (slice 7 plan 3.1): one per enrolled channel and model, whatever
/// the channel's status. A record is never edited; the unique (channel, model) index stops a second one.
/// </summary>
public static class SnapshotWriter
{
    public static async Task<int> WriteDueAsync(IAppDbContext db, DataSource source, SnapshotRules m,
        DateTimeOffset now, CancellationToken ct)
    {
        var written = 0;
        foreach (var kind in new[] { FormatModelKind.A, FormatModelKind.B })
        {
            written += await WriteAsync(db, source, kind, m, now, ct);
        }
        await db.SaveChangesAsync(ct);
        return written;
    }

    private static async Task<int> WriteAsync(IAppDbContext db, DataSource source, FormatModelKind kind, SnapshotRules m,
        DateTimeOffset now, CancellationToken ct)
    {
        var days = (kind == FormatModelKind.B ? m.AsOfDaysB : m.AsOfDaysA) + m.LabelWaitDays;
        var enrolledBy = now.AddDays(-days);
        var channels = await db.CohortChannels.AsNoTracking()
            .Where(c => c.Source == source && c.EnrolledAt != null && c.EnrolledAt <= enrolledBy
                && !db.ModelFeatureSnapshots.Any(s => s.CohortChannelId == c.Id && s.Model == kind))
            .ToListAsync(ct);
        if (channels.Count == 0)
        {
            return 0;
        }
        var ids = channels.Select(c => c.Id).ToList();
        var videos = (await db.CohortVideos.AsNoTracking().Where(v => v.Source == source && ids.Contains(v.CohortChannelId))
            .ToListAsync(ct)).ToLookup(v => v.CohortChannelId);
        var videoIds = videos.SelectMany(g => g).Select(v => v.Id).ToList();
        var labels = (await db.VideoLabels.AsNoTracking().Where(l => l.Source == source && videoIds.Contains(l.CohortVideoId))
            .ToListAsync(ct)).ToLookup(l => l.CohortVideoId);
        var rows = kind == FormatModelKind.B
            ? (await db.CohortVideoOutcomes.AsNoTracking()
                .Where(o => o.Source == source && o.Day == m.EarlyReadingDay && videoIds.Contains(o.CohortVideoId))
                .ToListAsync(ct)).ToLookup(o => o.CohortVideoId)
            : Enumerable.Empty<CohortVideoOutcome>().ToLookup(o => o.CohortVideoId);
        foreach (var c in channels)
        {
            var own = videos[c.Id].ToList();
            var inputs = new SnapshotInputs(c, own, [.. own.SelectMany(v => labels[v.Id])], [.. own.SelectMany(v => rows[v.Id])]);
            var asOf = SnapshotBuilder.AsOf(c, kind, m);
            db.ModelFeatureSnapshots.Add(new ModelFeatureSnapshot
            {
                Id = Guid.NewGuid(), CohortChannelId = c.Id, Model = kind, AsOfAt = asOf, WrittenAt = now,
                IsLate = SnapshotBuilder.IsLate(asOf, now, m),
                FeaturesJson = ModelJson.Write(SnapshotBuilder.Build(inputs, kind, m)), Source = source,
            });
        }
        return channels.Count;
    }
}
