using Microsoft.EntityFrameworkCore;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Services.FormatPredictor;

// The step's reads, and the version record written on a version's first run.
public sealed partial class LabellingStep
{
    private async Task<IReadOnlyList<LabelFormat>> LoadActiveFormatsAsync(CancellationToken ct)
    {
        var formats = await db.FormatDefinitions.AsNoTracking().Where(f => f.IsActive)
            .Select(f => new LabelFormat(f.Id, f.Key, f.Name, f.Description, f.ExpectedLength))
            .ToListAsync(ct);
        return [.. formats.OrderBy(f => f.Key, StringComparer.Ordinal)];
    }

    // The first run of a version fixes its prompt and its formats. A later prompt with another hash (a format
    // renamed, re-described, added or switched off) is drift: labelling waits for a new version.
    private async Task<bool> VersionMatchesAsync(DataSource source, string version, string hash,
        IReadOnlyList<LabelFormat> formats, CancellationToken ct)
    {
        var record = await db.LabellerVersionRecords.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Source == source && r.LabellerVersion == version, ct);
        if (record is not null)
        {
            return record.PromptHash == hash;
        }

        db.LabellerVersionRecords.Add(new LabellerVersionRecord
        {
            Source = source, LabellerVersion = version, CreatedAt = timeProvider.GetUtcNow(), PromptHash = hash,
            FormatIds = [.. formats.Select(f => f.Id)],
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    private Task<int> CallsTodayAsync(DataSource source, CancellationToken ct)
    {
        var today = QuotaDay.For(timeProvider.GetUtcNow());
        return db.LabellingCalls.CountAsync(c => c.Source == source && c.QuotaDay == today, ct);
    }

    // Videos with text, not vanished (nor their channel), and not yet labelled or exhausted for this version.
    // Videos whose calls have failed go last, so a few bad videos can't trip the failure stop every day.
    private async Task<IReadOnlyList<Guid>> LoadCandidatesAsync(Run run, CancellationToken ct)
    {
        var (source, version) = (run.Source, run.L.LabellerVersion);
        var rows = await db.CohortVideos.AsNoTracking()
            .Where(v => v.Source == source && v.Status != VideoTrackingStatus.Vanished
                && !db.CohortChannels.Any(c => c.Id == v.CohortChannelId && c.Status == CohortStatus.Vanished)
                && db.CohortVideoText.Any(t => t.CohortVideoId == v.Id)
                && !db.VideoLabels.Any(l => l.CohortVideoId == v.Id && l.LabellerVersion == version
                    && (l.LabelledAt != null || l.ExhaustedAt != null)))
            .Select(v => new
            {
                v.Id, v.VideoId, v.FirstSeenAt,
                Failed = db.VideoLabels.Any(l => l.CohortVideoId == v.Id && l.LabellerVersion == version && l.CallFailures > 0),
            })
            .ToListAsync(ct);
        return [.. rows.OrderBy(r => r.Failed).ThenBy(r => r.FirstSeenAt).ThenBy(r => r.VideoId, StringComparer.Ordinal)
            .Select(r => r.Id)];
    }

    // Null when the text went in the meantime: there is nothing to label.
    private async Task<LabelInput?> LoadInputAsync(Guid id, CancellationToken ct)
    {
        var video = await db.CohortVideos.AsNoTracking().Where(v => v.Id == id)
            .Select(v => new { v.VideoId, v.LikelyShort }).SingleOrDefaultAsync(ct);
        var title = await db.CohortVideoText.AsNoTracking().Where(t => t.CohortVideoId == id)
            .Select(t => t.Title).SingleOrDefaultAsync(ct);
        if (video is null || title is null)
        {
            return null;
        }

        var duration = await db.CohortVideoMetadata.AsNoTracking().Where(m => m.CohortVideoId == id)
            .Select(m => (int?)m.DurationSeconds).SingleOrDefaultAsync(ct);
        var flags = await db.CohortVideoFlags.AsNoTracking().Where(f => f.CohortVideoId == id)
            .Select(f => new { f.MadeForKids, f.CategoryId }).SingleOrDefaultAsync(ct);
        return new LabelInput(video.VideoId, title, duration, video.LikelyShort, flags?.MadeForKids, flags?.CategoryId);
    }

    private Task<VideoLabel?> FindLabelAsync(Guid videoId, string version, CancellationToken ct) =>
        db.VideoLabels.SingleOrDefaultAsync(l => l.CohortVideoId == videoId && l.LabellerVersion == version, ct);
}
