using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

public sealed partial class ExistenceSweepStep
{
    // Gap 3: finished, not absent (a pending confirm is tracking's), no snapshot today, and a stale confirmation
    // or metadata clock. Oldest due clock first.
    private async Task SweepStatsAsync(SweepState s, CancellationToken ct)
    {
        var today = s.Today;
        var cutoff = s.Cutoff;
        var channels = EligibleChannelIds(s);
        var due = await db.CohortVideos.AsNoTracking()
            .Where(v => v.Status == VideoTrackingStatus.Finished && v.AbsentSince == null && v.Source == s.Source
                && channels.Contains(v.CohortChannelId)
                && !db.CohortVideoSnapshots.Any(x => x.CohortVideoId == v.Id && x.CapturedOn == today)
                && ((v.LastConfirmedAt ?? v.FirstSeenAt) < cutoff
                    || (!db.CohortVideoMetadata.Any(m => m.CohortVideoId == v.Id) && v.FirstSeenAt < cutoff)
                    || db.CohortVideoMetadata.Any(m => m.CohortVideoId == v.Id && m.RefreshedAt < cutoff)))
            .Select(v => new
            {
                v.VideoId, v.FirstSeenAt, Confirmed = v.LastConfirmedAt ?? v.FirstSeenAt,
                MetadataAt = db.CohortVideoMetadata.Where(m => m.CohortVideoId == v.Id).Max(m => (DateTimeOffset?)m.RefreshedAt),
            })
            .ToListAsync(ct);
        var ordered = due
            .OrderBy(d => Older(d.Confirmed, d.MetadataAt ?? d.FirstSeenAt))
            .ThenBy(d => d.VideoId, StringComparer.Ordinal)
            .Select(d => d.VideoId);

        foreach (var chunk in ordered.Chunk(ItemsPerCall))
        {
            var outcome = await SplittingBatchCaller.CallAsync<VideoStats>(chunk, dataSource.GetVideoStatsAsync,
                x => x.VideoId, logger, ct);
            s.Totals.VideosFailed += outcome.Failed.Count;
            await SaveWithFallbackAsync(s, chunk, (ids, c) => StageStatsAsync(s, ids, outcome, c), "stats", ct);
            if (outcome.StopCode is not null)
            {
                s.StatsStop = outcome.StopCode;
                logger.LogWarning("Existence sweep stats reads stopped by {Code}", outcome.StopCode);
                return;
            }
        }
    }

    // Gaps 4 and 5: a return refreshes metadata and adds today's snapshot, never deadlines or outcomes; an
    // omission only queues tracking's confirm check.
    private async Task<Tally> StageStatsAsync(SweepState s, IReadOnlyList<string> videoIds, VideoBatchOutcome<VideoStats> outcome,
        CancellationToken ct)
    {
        var tally = new Tally();
        var today = s.Today;
        var videos = await db.CohortVideos.Where(v => videoIds.Contains(v.VideoId) && v.Source == s.Source).ToListAsync(ct);
        var ids = videos.Select(v => v.Id).ToList();
        var metadata = await db.CohortVideoMetadata.Where(m => ids.Contains(m.CohortVideoId)).ToDictionaryAsync(m => m.CohortVideoId, ct);
        var capturedToday = (await db.CohortVideoSnapshots.AsNoTracking()
            .Where(x => ids.Contains(x.CohortVideoId) && x.CapturedOn == today)
            .Select(x => x.CohortVideoId).ToListAsync(ct)).ToHashSet();

        foreach (var video in videos)
        {
            if (outcome.Returned.TryGetValue(video.VideoId, out var stats))
            {
                MarkSeen(video, s.Now);
                UpsertMetadata(s, video, metadata.GetValueOrDefault(video.Id), stats);
                if (!capturedToday.Contains(video.Id))
                {
                    db.CohortVideoSnapshots.Add(new CohortVideoSnapshot
                    {
                        CohortVideoId = video.Id, CapturedOn = today, Views = stats.Views, Likes = stats.Likes,
                        Comments = stats.Comments, CapturedAt = s.Now, Source = s.Source,
                    });
                }

                tally.VideosRefreshed++;
            }
            else if (outcome.Omitted.Contains(video.VideoId))
            {
                video.AbsentSince ??= s.Now;
                tally.VideosOmitted++;
            }
        }

        return tally;
    }

    private void UpsertMetadata(SweepState s, CohortVideo video, CohortVideoMetadata? metadata, VideoStats stats)
    {
        if (metadata is null)
        {
            metadata = new CohortVideoMetadata { CohortVideoId = video.Id };
            db.CohortVideoMetadata.Add(metadata);
        }

        metadata.PublishedAt = stats.PublishedAt;
        metadata.DurationSeconds = stats.DurationSeconds;
        metadata.RefreshedAt = s.Now;
        metadata.Source = s.Source;
        video.LikelyShort = LikelyShortRule.IsLikelyShort(stats.DurationSeconds, s.T.LikelyShortMaxSeconds);
    }

    // Gap 6: videos that already have a flags row (a missing one is tracking's), with stale flags or stale or
    // missing text. Oldest due clock first.
    private async Task SweepDetailsAsync(SweepState s, CancellationToken ct)
    {
        var cutoff = s.Cutoff;
        var channels = EligibleChannelIds(s);
        var due = await db.CohortVideos.AsNoTracking()
            .Where(v => v.Status != VideoTrackingStatus.Vanished && v.Source == s.Source && channels.Contains(v.CohortChannelId)
                && db.CohortVideoFlags.Any(f => f.CohortVideoId == v.Id)
                && (db.CohortVideoFlags.Any(f => f.CohortVideoId == v.Id && f.RefreshedAt < cutoff)
                    || !db.CohortVideoText.Any(t => t.CohortVideoId == v.Id && t.RefreshedAt >= cutoff)))
            .Select(v => new
            {
                v.VideoId,
                FlagsAt = db.CohortVideoFlags.Where(f => f.CohortVideoId == v.Id).Max(f => (DateTimeOffset?)f.RefreshedAt),
                TextAt = db.CohortVideoText.Where(t => t.CohortVideoId == v.Id).Max(t => (DateTimeOffset?)t.RefreshedAt),
            })
            .ToListAsync(ct);
        var ordered = due
            .OrderBy(d => Older(d.FlagsAt, d.TextAt))
            .ThenBy(d => d.VideoId, StringComparer.Ordinal)
            .Select(d => d.VideoId);

        foreach (var chunk in ordered.Chunk(ItemsPerCall))
        {
            var outcome = await SplittingBatchCaller.CallAsync<VideoDetails>(chunk, dataSource.GetVideoDetailsAsync,
                x => x.VideoId, logger, ct);
            await SaveWithFallbackAsync(s, chunk, (ids, c) => StageDetailsAsync(s, ids, outcome, c), "details", ct);
            if (outcome.StopCode is not null)
            {
                s.SharedStop = outcome.StopCode;
                logger.LogWarning("Existence sweep Shared work stopped by {Code}", outcome.StopCode);
                return;
            }
        }
    }

    // Gap 7: a return refreshes flags and text from the one call; an omission is no evidence and writes nothing.
    private async Task<Tally> StageDetailsAsync(SweepState s, IReadOnlyList<string> videoIds,
        VideoBatchOutcome<VideoDetails> outcome, CancellationToken ct)
    {
        var tally = new Tally();
        var videos = await db.CohortVideos.Where(v => videoIds.Contains(v.VideoId) && v.Source == s.Source).ToListAsync(ct);
        foreach (var video in videos.Where(v => outcome.Returned.ContainsKey(v.VideoId)))
        {
            var details = outcome.Returned[video.VideoId];
            MarkSeen(video, s.Now);
            var flags = await db.CohortVideoFlags.FindAsync([video.Id], ct);
            if (flags is null)
            {
                flags = new CohortVideoFlags { CohortVideoId = video.Id, CategoryId = details.CategoryId };
                db.CohortVideoFlags.Add(flags);
            }

            flags.MadeForKids = details.MadeForKids;
            flags.CategoryId = details.CategoryId;
            flags.RefreshedAt = s.Now;
            flags.Source = s.Source;
            var text = await db.CohortVideoText.FindAsync([video.Id], ct);
            if (text is null)
            {
                text = new CohortVideoText { CohortVideoId = video.Id, Title = details.Title };
                db.CohortVideoText.Add(text);
            }

            text.Title = details.Title;
            text.RefreshedAt = s.Now;
            text.Source = s.Source;
            tally.DetailsRefreshed++;
        }

        return tally;
    }

    /// <summary>The older of two clocks; a missing clock (row absent) is the most overdue of all.</summary>
    private static DateTimeOffset Older(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null || b is null ? DateTimeOffset.MinValue : a < b ? a.Value : b.Value;

    /// <summary>Section 16's seen bookkeeping: seen and confirmed now, absence ended, misses reset, LastMissAt kept.</summary>
    private static void MarkSeen(CohortVideo video, DateTimeOffset now)
    {
        video.LastSeenAt = now;
        video.LastConfirmedAt = now;
        video.AbsentSince = null;
        video.ConsecutiveMisses = 0;
    }
}
