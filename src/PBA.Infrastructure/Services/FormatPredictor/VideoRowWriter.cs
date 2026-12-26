using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The video row writes <see cref="TrackingStep"/> and <see cref="ExistenceSweepStep"/> share, so the two writers
/// of the same rows can't drift apart: section 16's seen bookkeeping, the metadata and deadlines from one stats
/// answer, and the flags and text upsert from one details answer. All only stage changes; the caller saves.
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

    /// <summary>
    /// Applies one stats answer: the video is seen, its metadata row is created or refreshed, and LikelyShort follows
    /// the duration. While the video is tracked its deadlines follow the stats publish time, and the answer that
    /// creates the metadata row flags a shift over one hour (plan gap 2), whichever step gets that answer first. A
    /// finished or vanished video's deadlines are left alone: its outcomes are already settled.
    /// </summary>
    public static void ApplyStats(ApplicationDbContext db, CohortVideo video, CohortVideoMetadata? metadata, VideoStats stats,
        StatsWrite write, ILogger logger)
    {
        MarkSeen(video, write.Now);
        var created = metadata is null;
        if (metadata is null)
        {
            metadata = new CohortVideoMetadata { CohortVideoId = video.Id };
            db.CohortVideoMetadata.Add(metadata);
        }

        metadata.PublishedAt = stats.PublishedAt;
        metadata.DurationSeconds = stats.DurationSeconds;
        metadata.RefreshedAt = write.Now;
        metadata.Source = write.Source;
        video.LikelyShort = LikelyShortRule.IsLikelyShort(stats.DurationSeconds, write.T.LikelyShortMaxSeconds);
        if (video.Status != VideoTrackingStatus.Tracking)
        {
            return;
        }

        var shift = VideoSettler.ApplyDeadlines(video, stats.PublishedAt, write.T);
        if (created && shift > TimeSpan.FromHours(1))
        {
            video.PublishTimeMismatch = true;
            logger.LogWarning("Cohort video {CohortVideoId}: stats publish time moved its deadlines by {Shift}", video.Id, shift);
        }
    }

    /// <summary>The run's clock, thresholds and source that a stats write needs.</summary>
    public readonly record struct StatsWrite(DateTimeOffset Now, TrackingThresholds T, DataSource Source);

    /// <summary>Upserts the video's flags and text rows from one details answer, both refreshed now. Marks the video
    /// title-changed when the title differs, or when the text row has to be created: on a first read that predates
    /// any label, and after the text was deleted a change can't be ruled out. <paramref name="video"/> must be
    /// tracked.</summary>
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
            video.TitleChangedAt = now;
        }
        else if (!string.Equals(text.Title, details.Title, StringComparison.Ordinal))
        {
            video.TitleChangedAt = now;
        }

        text.Title = details.Title;
        text.RefreshedAt = now;
        text.Source = source;
    }
}
