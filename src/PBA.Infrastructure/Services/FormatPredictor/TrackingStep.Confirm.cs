using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

public sealed partial class TrackingStep
{
    // Gap 5: every absent video gets one details call a day, oldest absence first, finished ones included.
    // Only an omission here can count a miss; a failed call sets nothing, so the check is retried next run.
    private async Task ConfirmAsync(RunState run, CancellationToken ct)
    {
        var today = run.Today;
        var channels = EligibleChannelIds(run);
        var candidates = await db.CohortVideos.AsNoTracking()
            .Where(v => v.AbsentSince != null && v.Status != VideoTrackingStatus.Vanished && v.Source == run.Source
                && (v.LastConfirmCheckOn == null || v.LastConfirmCheckOn != today) && channels.Contains(v.CohortChannelId))
            .Select(v => new { v.VideoId, v.AbsentSince })
            .ToListAsync(ct);
        var ordered = candidates.OrderBy(c => c.AbsentSince).ThenBy(c => c.VideoId, StringComparer.Ordinal).Select(c => c.VideoId);

        foreach (var chunk in ordered.Chunk(VideosPerCall))
        {
            var outcome = await SplittingBatchCaller.CallAsync<VideoDetails>(chunk, dataSource.GetVideoDetailsAsync,
                d => d.VideoId, logger, ct);
            await SaveWithFallbackAsync(run, chunk, (ids, c) => StageConfirmAsync(run, ids, outcome, c), "confirm", ct);
            if (StoppedShared(run, outcome.StopCode))
            {
                return;
            }
        }
    }

    private async Task<Tally> StageConfirmAsync(RunState run, IReadOnlyList<string> videoIds,
        VideoBatchOutcome<VideoDetails> outcome, CancellationToken ct)
    {
        var tally = new Tally();
        var videos = await db.CohortVideos.Where(v => videoIds.Contains(v.VideoId) && v.Source == run.Source).ToListAsync(ct);
        foreach (var video in videos)
        {
            if (outcome.Returned.TryGetValue(video.VideoId, out var details))
            {
                // Every column comes from this one call, so flags and text are refreshed too.
                MarkSeen(video, run.Now);
                await UpsertDetailsAsync(run, video, details, ct);
                tally.ConfirmChecks++;
            }
            else if (outcome.Omitted.Contains(video.VideoId))
            {
                tally.ConfirmChecks++;
                ApplyVideoMiss(run, video, tally);
            }
        }

        return tally;
    }

    // Gap 6 and 7: a counted miss on a later quota day, at least MinHoursBetweenMisses apart; the second one
    // vanishes the video. A vanish writes no result row and no raw row.
    private void ApplyVideoMiss(RunState run, CohortVideo video, Tally tally)
    {
        video.LastConfirmCheckOn = run.Today;
        if (!MissRule.Counts(video.LastMissAt, run.Now, run.T.MinHoursBetweenMisses))
        {
            return;
        }

        video.ConsecutiveMisses++;
        video.LastMissAt = run.Now;
        tally.MissesCounted++;
        if (MissRule.Vanishes(video.ConsecutiveMisses, run.T.VanishAfterMisses))
        {
            video.Status = VideoTrackingStatus.Vanished;
            video.VanishedAt = run.Now;
            tally.VideosVanished++;
            logger.LogInformation("Video {VideoId} vanished after {Misses} counted misses", video.VideoId, video.ConsecutiveMisses);
        }
    }

    private async Task UpsertDetailsAsync(RunState run, CohortVideo video, VideoDetails details, CancellationToken ct)
    {
        var flags = await db.CohortVideoFlags.FindAsync([video.Id], ct);
        if (flags is null)
        {
            flags = new CohortVideoFlags { CohortVideoId = video.Id, CategoryId = details.CategoryId };
            db.CohortVideoFlags.Add(flags);
        }

        flags.MadeForKids = details.MadeForKids;
        flags.CategoryId = details.CategoryId;
        flags.RefreshedAt = run.Now;
        flags.Source = run.Source;

        var text = await db.CohortVideoText.FindAsync([video.Id], ct);
        if (text is null)
        {
            text = new CohortVideoText { CohortVideoId = video.Id, Title = details.Title };
            db.CohortVideoText.Add(text);
        }

        text.Title = details.Title;
        text.RefreshedAt = run.Now;
        text.Source = run.Source;
    }

    private bool StoppedShared(RunState run, string? stopCode)
    {
        if (stopCode is null)
        {
            return false;
        }

        run.SharedStop = stopCode;
        logger.LogWarning("Tracking Shared-bucket work stopped by {Code}", stopCode);
        return true;
    }
}
