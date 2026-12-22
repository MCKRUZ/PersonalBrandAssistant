using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

public sealed partial class TrackingStep
{
    // Gap 8: channels with a pending absence marker not yet checked today. Run twice: before the uploads checks
    // and again after them, when the same query picks up the channels those checks just marked.
    private async Task CheckChannelsAsync(RunState run, CancellationToken ct)
    {
        var today = run.Today;
        var channels = EligibleChannelIds(run);
        var pending = await db.CohortChannelTracking.AsNoTracking()
            .Where(t => t.AbsentSince != null && (t.LastChannelCheckOn == null || t.LastChannelCheckOn != today)
                && channels.Contains(t.CohortChannelId))
            .Join(db.CohortChannels.AsNoTracking(), t => t.CohortChannelId, c => c.Id,
                (t, c) => new { c.Id, c.ChannelId, t.AbsentSince })
            .ToListAsync(ct);
        var ordered = pending.OrderBy(p => p.AbsentSince).ThenBy(p => p.ChannelId, StringComparer.Ordinal)
            .Select(p => (p.Id, p.ChannelId)).ToList();

        foreach (var chunk in ordered.Chunk(VideosPerCall))
        {
            var (found, code) = await ReadChannelsAsync([.. chunk.Select(c => c.ChannelId)], ct);
            if (StoppedShared(run, SplittingBatchCaller.IsStop(code) ? code : null))
            {
                return;
            }

            if (found is null)
            {
                logger.LogWarning("Tracking channel check for {Count} channels failed with {Code}; retried next run", chunk.Length, code);
                continue;
            }

            foreach (var (id, channelId) in chunk)
            {
                await ApplyChannelCheckAsync(run, id, found.GetValueOrDefault(channelId), ct);
            }
        }
    }

    // Null facts with a code on failure. A not-found answer means every channel was omitted.
    private async Task<(IReadOnlyDictionary<string, ChannelFacts>? Found, string? Code)> ReadChannelsAsync(
        IReadOnlyList<string> channelIds, CancellationToken ct)
    {
        Result<IReadOnlyList<ChannelFacts>> result;
        try
        {
            result = await dataSource.GetChannelsAsync(channelIds, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Tracking could not read {Count} channels", channelIds.Count);
            return (null, PublicChannelErrorCodes.Upstream);
        }

        if (result.IsSuccess)
        {
            return (result.Value!.ToDictionary(f => f.ChannelId, StringComparer.Ordinal), null);
        }

        var code = PublicChannelErrorCodes.CodeOf(result) ?? PublicChannelErrorCodes.Upstream;
        return code == PublicChannelErrorCodes.NotFound
            ? (new Dictionary<string, ChannelFacts>(StringComparer.Ordinal), null)
            : (null, code);
    }

    // The tracker is empty here: the vanish rule saves everything staged, for this channel only, then clears it.
    private async Task ApplyChannelCheckAsync(RunState run, Guid cohortChannelId, ChannelFacts? found, CancellationToken ct)
    {
        var countedUploads = found is not null && await StageReturnedChannelAsync(run, cohortChannelId, found, ct);
        var outcome = await vanishRule.ApplyAsync(cohortChannelId,
            found is null ? ChannelObservation.Omitted : ChannelObservation.Returned, run.T, run.Now, ct);
        if (outcome == ChannelCheckOutcome.SaveFailed)
        {
            return;
        }

        run.Totals.UploadsChecksSucceeded += countedUploads ? 1 : 0;
        run.Totals.MissesCounted += outcome is ChannelCheckOutcome.MissCounted or ChannelCheckOutcome.Vanished ? 1 : 0;
        run.Totals.ChannelsVanished += outcome == ChannelCheckOutcome.Vanished ? 1 : 0;
    }

    // Gap 9: a live channel whose uploads check today was not found had a successful check that found nothing.
    // A marker from an earlier day, or a day that already counted a success, is just cleared, never back-counted.
    private async Task<bool> StageReturnedChannelAsync(RunState run, Guid cohortChannelId, ChannelFacts found, CancellationToken ct)
    {
        var metadata = await db.CohortChannelMetadata.FindAsync([cohortChannelId], ct);
        if (metadata is null)
        {
            metadata = new CohortChannelMetadata { CohortChannelId = cohortChannelId, UploadsPlaylistId = found.UploadsPlaylistId };
            db.CohortChannelMetadata.Add(metadata);
        }

        metadata.AccountCreatedAt = found.AccountCreatedAt;
        metadata.UploadsPlaylistId = found.UploadsPlaylistId;
        metadata.RefreshedAt = run.Now;
        metadata.Source = run.Source;

        var tracking = await db.CohortChannelTracking.FindAsync([cohortChannelId], ct);
        var notFoundToday = tracking is { AbsentSince: { } absent } && tracking.LastUploadsCheckOn == run.Today
            && QuotaDay.For(absent) == run.Today
            && (tracking.LastSuccessfulCheckAt is not { } last || QuotaDay.For(last) != run.Today);
        if (!notFoundToday)
        {
            return false;
        }

        tracking!.UploadsChecksSucceeded++;
        tracking.LastSuccessfulCheckAt = run.Now;
        return true;
    }

    // Gaps 10, 11 and 13: one uploads check a day per open channel, never-succeeded first; one save per channel.
    private async Task CheckUploadsAsync(RunState run, CancellationToken ct)
    {
        var channels = await LoadUploadsChannelsAsync(run, ct);
        var window = TimeSpan.FromDays(run.T.ObservationDays + run.T.UploadsGraceDays);
        foreach (var closed in channels.Where(c => run.Now >= c.EnrolledAt + window && c.Tracking?.WindowClosedAt is null))
        {
            await CloseWindowAsync(run, closed.Id, ct);
        }

        var open = channels.Where(c => run.Now < c.EnrolledAt + window && c.Tracking?.LastUploadsCheckOn != run.Today)
            .ToDictionary(c => c.Id);
        var ordered = TrackingPlanner.OrderUploadsChecks(
            [.. open.Values.Select(c => new UploadsCandidate(c.Id, c.ChannelId, c.Tracking?.LastSuccessfulCheckAt))]);
        foreach (var candidate in ordered)
        {
            if (run.SharedStop is not null)
            {
                return;
            }

            var channel = open[candidate.CohortChannelId];
            if (channel.PlaylistId is null)
            {
                logger.LogWarning("Channel {ChannelId} has no metadata row; uploads check skipped and not counted", channel.ChannelId);
                continue;
            }

            await CheckOneUploadsAsync(run, channel, ct);
        }
    }

    private async Task<List<UploadsChannel>> LoadUploadsChannelsAsync(RunState run, CancellationToken ct)
    {
        var eligible = EligibleChannelIds(run);
        var channels = await db.CohortChannels.AsNoTracking().Where(c => eligible.Contains(c.Id))
            .Select(c => new { c.Id, c.ChannelId, c.EnrolledAt }).ToListAsync(ct);
        var ids = channels.Select(c => c.Id).ToList();
        var tracking = await db.CohortChannelTracking.AsNoTracking().Where(t => ids.Contains(t.CohortChannelId))
            .ToDictionaryAsync(t => t.CohortChannelId, ct);
        var playlists = await db.CohortChannelMetadata.AsNoTracking().Where(m => ids.Contains(m.CohortChannelId))
            .ToDictionaryAsync(m => m.CohortChannelId, m => m.UploadsPlaylistId, ct);
        return [.. channels.Select(c => new UploadsChannel(c.Id, c.ChannelId, c.EnrolledAt!.Value,
            tracking.GetValueOrDefault(c.Id), playlists.GetValueOrDefault(c.Id)))];
    }

    private async Task CloseWindowAsync(RunState run, Guid cohortChannelId, CancellationToken ct)
    {
        try
        {
            var channel = await db.CohortChannels.SingleAsync(c => c.Id == cohortChannelId, ct);
            var tracking = await vanishRule.GetOrAddTrackingAsync(channel, run.Now, ct);
            tracking.WindowClosedAt ??= run.Now;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not close the uploads window of cohort channel {CohortChannelId}", cohortChannelId);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    // Gap 11: every attempted check sets the check day. NotApproved ends Shared work and counts nothing;
    // NotFound counts nothing and marks the channel for a channel check; every other failure counts failed.
    private async Task CheckOneUploadsAsync(RunState run, UploadsChannel target, CancellationToken ct)
    {
        var (items, code) = await ReadUploadsAsync(run, target, ct);
        if (code == PublicChannelErrorCodes.NotApproved)
        {
            StoppedShared(run, code);
            return;
        }

        try
        {
            var channel = await db.CohortChannels.SingleAsync(c => c.Id == target.Id, ct);
            var tracking = await vanishRule.GetOrAddTrackingAsync(channel, run.Now, ct);
            tracking.LastUploadsCheckOn = run.Today;
            var tally = new Tally();
            if (code is null)
            {
                tracking.UploadsChecksSucceeded++;
                tracking.LastSuccessfulCheckAt = run.Now;
                tally.UploadsChecksSucceeded++;
                await RegisterAsync(run, channel, items, tally, ct);
            }
            else if (code == PublicChannelErrorCodes.NotFound)
            {
                tracking.AbsentSince ??= run.Now;
            }
            else
            {
                tracking.UploadsChecksFailed++;
                tally.UploadsChecksFailed++;
            }

            await db.SaveChangesAsync(ct);
            run.Totals.Add(tally);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Uploads check for channel {ChannelId} could not be saved; counting it failed", target.ChannelId);
            db.ChangeTracker.Clear();
            await RecordFailedUploadsCheckAsync(run, target.Id, ct);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        StoppedShared(run, SplittingBatchCaller.IsStop(code) ? code : null);
    }

    private async Task RecordFailedUploadsCheckAsync(RunState run, Guid cohortChannelId, CancellationToken ct)
    {
        try
        {
            var channel = await db.CohortChannels.SingleAsync(c => c.Id == cohortChannelId, ct);
            var tracking = await vanishRule.GetOrAddTrackingAsync(channel, run.Now, ct);
            tracking.UploadsChecksFailed++;
            tracking.LastUploadsCheckOn = run.Today;
            await db.SaveChangesAsync(ct);
            run.Totals.UploadsChecksFailed++;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not record a failed uploads check for cohort channel {CohortChannelId}", cohortChannelId);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    // Newest first: stops after the page whose oldest item predates enrolment, or at MaxUploadPages.
    private async Task<(List<UploadItem> Items, string? Code)> ReadUploadsAsync(RunState run, UploadsChannel target,
        CancellationToken ct)
    {
        var items = new List<UploadItem>();
        string? token = null;
        var pages = 0;
        do
        {
            Result<UploadsPage> page;
            try
            {
                page = await dataSource.GetUploadsPageAsync(target.PlaylistId!, token, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Uploads page for channel {ChannelId} threw", target.ChannelId);
                return ([], PublicChannelErrorCodes.Upstream);
            }

            if (!page.IsSuccess)
            {
                return ([], PublicChannelErrorCodes.CodeOf(page) ?? PublicChannelErrorCodes.Upstream);
            }

            items.AddRange(page.Value!.Items);
            token = page.Value.NextPageToken;
            pages++;
            if (page.Value.Items.Any(i => i.VideoPublishedAt < target.EnrolledAt))
            {
                break;
            }
        }
        while (token is not null && pages < run.MaxUploadPages);

        return (items, null);
    }

    // Gap 13: only videos published inside the observation window, once each. A listed video already marked
    // vanished records its reappearance and is not revived.
    private async Task RegisterAsync(RunState run, CohortChannel channel, IReadOnlyList<UploadItem> items, Tally tally,
        CancellationToken ct)
    {
        var from = channel.EnrolledAt!.Value;
        var end = from.AddDays(run.T.ObservationDays);
        var inWindow = items.Where(i => i.VideoPublishedAt >= from && i.VideoPublishedAt < end)
            .DistinctBy(i => i.VideoId, StringComparer.Ordinal).ToList();
        var ids = inWindow.Select(i => i.VideoId).ToList();
        var existing = await db.CohortVideos.Where(v => ids.Contains(v.VideoId)).ToListAsync(ct);
        foreach (var vanished in existing.Where(v => v.Status == VideoTrackingStatus.Vanished))
        {
            vanished.ReappearedAt ??= run.Now;
        }

        var known = existing.Select(v => v.VideoId).ToHashSet(StringComparer.Ordinal);
        foreach (var item in inWindow.Where(i => !known.Contains(i.VideoId)))
        {
            var video = new CohortVideo
            {
                VideoId = item.VideoId, CohortChannelId = channel.Id, FirstSeenAt = run.Now,
                Status = VideoTrackingStatus.Tracking, Source = channel.Source,
            };
            VideoSettler.ApplyDeadlines(video, item.VideoPublishedAt, run.T);
            db.CohortVideos.Add(video);
            tally.VideosRegistered++;
        }
    }

    // Gap 15: non-vanished videos with no flags row, oldest first seen first. An omission does nothing here.
    private async Task FetchDetailsAsync(RunState run, CancellationToken ct)
    {
        var channels = EligibleChannelIds(run);
        var candidates = await db.CohortVideos.AsNoTracking()
            .Where(v => v.Status != VideoTrackingStatus.Vanished && v.Source == run.Source && channels.Contains(v.CohortChannelId)
                && !db.CohortVideoFlags.Any(f => f.CohortVideoId == v.Id))
            .Select(v => new DetailsCandidate(v.Id, v.VideoId, v.FirstSeenAt))
            .ToListAsync(ct);

        foreach (var chunk in TrackingPlanner.OrderDetails(candidates).Select(c => c.VideoId).Chunk(VideosPerCall))
        {
            var outcome = await SplittingBatchCaller.CallAsync<VideoDetails>(chunk, dataSource.GetVideoDetailsAsync,
                d => d.VideoId, logger, ct);
            await SaveWithFallbackAsync(run, chunk, (ids, c) => StageDetailsAsync(run, ids, outcome, c), "details", ct);
            if (StoppedShared(run, outcome.StopCode))
            {
                return;
            }
        }
    }

    private async Task<Tally> StageDetailsAsync(RunState run, IReadOnlyList<string> videoIds,
        VideoBatchOutcome<VideoDetails> outcome, CancellationToken ct)
    {
        var tally = new Tally();
        var videos = await db.CohortVideos.Where(v => videoIds.Contains(v.VideoId) && v.Source == run.Source).ToListAsync(ct);
        foreach (var video in videos.Where(v => outcome.Returned.ContainsKey(v.VideoId)))
        {
            await VideoRowWriter.UpsertDetailsAsync(db, video, outcome.Returned[video.VideoId], run.Now, run.Source, ct);
            video.LastSeenAt = run.Now;
            video.LastConfirmedAt = run.Now;
            tally.DetailsWritten++;
        }

        return tally;
    }

    private sealed record UploadsChannel(Guid Id, string ChannelId, DateTimeOffset EnrolledAt, CohortChannelTracking? Tracking,
        string? PlaylistId);
}
