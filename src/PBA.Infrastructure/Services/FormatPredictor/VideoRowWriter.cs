using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The video row writes <see cref="TrackingStep"/> and <see cref="ExistenceSweepStep"/> share, so the two writers
/// of the same rows can't drift apart: section 16's seen bookkeeping, and the flags and text upsert from one
/// videos.list answer. Both only stage changes; the caller saves.
/// </summary>
internal static class VideoRowWriter
{
    /// <summary>The API returned the video: it is seen and confirmed now, its absence ends and its misses reset.
    /// LastMissAt is kept, since only a counted miss writes it.</summary>
    public static void MarkSeen(CohortVideo video, DateTimeOffset now)
    {
        video.LastSeenAt = now;
        video.LastConfirmedAt = now;
        video.AbsentSince = null;
        video.ConsecutiveMisses = 0;
    }

    /// <summary>Upserts the video's flags and text rows from one details answer, both refreshed now.</summary>
    public static async Task UpsertDetailsAsync(ApplicationDbContext db, CohortVideo video, VideoDetails details,
        DateTimeOffset now, DataSource source, CancellationToken ct)
    {
        var flags = await db.CohortVideoFlags.FindAsync([video.Id], ct);
        if (flags is null)
        {
            flags = new CohortVideoFlags { CohortVideoId = video.Id, CategoryId = details.CategoryId };
            db.CohortVideoFlags.Add(flags);
        }

        flags.MadeForKids = details.MadeForKids;
        flags.CategoryId = details.CategoryId;
        flags.RefreshedAt = now;
        flags.Source = source;

        var text = await db.CohortVideoText.FindAsync([video.Id], ct);
        if (text is null)
        {
            text = new CohortVideoText { CohortVideoId = video.Id, Title = details.Title };
            db.CohortVideoText.Add(text);
        }

        text.Title = details.Title;
        text.RefreshedAt = now;
        text.Source = source;
    }
}
