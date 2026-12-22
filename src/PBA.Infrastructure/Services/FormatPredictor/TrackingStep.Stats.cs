using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

public sealed partial class TrackingStep
{
    // A stats return is the daily reading. Past SettleBy no reading can count, so the settle pass takes over.
    private async Task ReadStatsAsync(RunState run, CancellationToken ct)
    {
        var today = run.Today;
        var early = run.T.EarlyReadingDay;
        var channels = EligibleChannelIds(run);
        var candidates = await db.CohortVideos.AsNoTracking()
            .Where(v => v.Status == VideoTrackingStatus.Tracking && v.SettleBy > run.Now && v.Source == run.Source
                && channels.Contains(v.CohortChannelId)
                && !db.CohortVideoSnapshots.Any(s => s.CohortVideoId == v.Id && s.CapturedOn == today))
            .Select(v => new StatsCandidate(v.Id, v.VideoId, v.EarlySettleBy, v.SettleBy,
                db.CohortVideoOutcomes.Any(o => o.CohortVideoId == v.Id && o.Day == early)))
            .ToListAsync(ct);

        var ordered = TrackingPlanner.OrderStats(candidates, run.T.LateToleranceDays, run.Now);
        foreach (var chunk in ordered.Select(c => c.VideoId).Chunk(VideosPerCall))
        {
            var outcome = await SplittingBatchCaller.CallAsync<VideoStats>(chunk, dataSource.GetVideoStatsAsync,
                s => s.VideoId, logger, ct);
            await SaveWithFallbackAsync(run, chunk, (ids, c) => StageStatsAsync(run, ids, outcome, c), "stats", ct);
            if (outcome.StopCode is not null)
            {
                run.StatsStop = outcome.StopCode;
                logger.LogWarning("Tracking stats reads stopped by {Code}", outcome.StopCode);
                return;
            }
        }
    }

    private async Task<Tally> StageStatsAsync(RunState run, IReadOnlyList<string> videoIds, VideoBatchOutcome<VideoStats> outcome,
        CancellationToken ct)
    {
        var tally = new Tally();
        var videos = await db.CohortVideos.Where(v => videoIds.Contains(v.VideoId) && v.Source == run.Source).ToListAsync(ct);
        var ids = videos.Select(v => v.Id).ToList();
        var metadata = await db.CohortVideoMetadata.Where(m => ids.Contains(m.CohortVideoId)).ToDictionaryAsync(m => m.CohortVideoId, ct);
        var snapshots = (await db.CohortVideoSnapshots.AsNoTracking().Where(s => ids.Contains(s.CohortVideoId)).ToListAsync(ct))
            .ToLookup(s => s.CohortVideoId);

        foreach (var video in videos)
        {
            if (outcome.Returned.TryGetValue(video.VideoId, out var stats))
            {
                var stored = snapshots[video.Id].ToList();
                ApplyStats(run, video, metadata.GetValueOrDefault(video.Id), stats);
                tally.Readings += AddSnapshot(run, video, stored, stats);
                var readings = stored.Select(s => new ViewReading(s.CapturedAt, s.Views))
                    .Append(new ViewReading(run.Now, stats.Views)).ToList();
                tally.OutcomesWritten += await settler.SettleAsync(video, readings, run.T, run.Now, ct);
            }
            else if (outcome.Omitted.Contains(video.VideoId))
            {
                // Only a confirm check can count a miss; a stats omission just queues one.
                video.AbsentSince ??= run.Now;
                tally.Omitted++;
            }
        }

        return tally;
    }

    // Gap 2: the response that creates the metadata row moves both deadlines to the stats publish time and
    // flags a shift over one hour. Later responses re-apply deadlines without re-flagging.
    private void ApplyStats(RunState run, CohortVideo video, CohortVideoMetadata? metadata, VideoStats stats)
    {
        MarkSeen(video, run.Now);
        if (metadata is null)
        {
            db.CohortVideoMetadata.Add(new CohortVideoMetadata
            {
                CohortVideoId = video.Id, PublishedAt = stats.PublishedAt, DurationSeconds = stats.DurationSeconds,
                RefreshedAt = run.Now, Source = run.Source,
            });
            var shift = VideoSettler.ApplyDeadlines(video, stats.PublishedAt, run.T);
            if (shift > TimeSpan.FromHours(1))
            {
                video.PublishTimeMismatch = true;
                logger.LogWarning("Video {VideoId}: stats publish time moved its deadlines by {Shift}", video.VideoId, shift);
            }
        }
        else
        {
            metadata.PublishedAt = stats.PublishedAt;
            metadata.DurationSeconds = stats.DurationSeconds;
            metadata.RefreshedAt = run.Now;
            VideoSettler.ApplyDeadlines(video, metadata.PublishedAt, run.T);
        }

        video.LikelyShort = LikelyShortRule.IsLikelyShort(stats.DurationSeconds, run.T.LikelyShortMaxSeconds);
    }

    // One snapshot per video per quota day: the first capture of the day stands.
    private int AddSnapshot(RunState run, CohortVideo video, IReadOnlyList<CohortVideoSnapshot> stored, VideoStats stats)
    {
        if (stored.Any(s => s.CapturedOn == run.Today))
        {
            return 0;
        }

        db.CohortVideoSnapshots.Add(new CohortVideoSnapshot
        {
            CohortVideoId = video.Id, CapturedOn = run.Today, Views = stats.Views, Likes = stats.Likes, Comments = stats.Comments,
            CapturedAt = run.Now, Source = run.Source,
        });
        return 1;
    }

    /// <summary>The API returned the video: it is seen and confirmed now, its absence ends and its misses reset.
    /// LastMissAt is kept, since only a counted miss writes it.</summary>
    private static void MarkSeen(CohortVideo video, DateTimeOffset now)
    {
        video.LastSeenAt = now;
        video.LastConfirmedAt = now;
        video.AbsentSince = null;
        video.ConsecutiveMisses = 0;
    }
}
