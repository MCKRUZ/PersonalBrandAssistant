using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;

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

        // Through the splitter, as the video reads are, so a channel Google returns without a needed field fails
        // alone and the rest of its batch is still checked. A failed channel is retried next run.
        foreach (var chunk in ordered.Chunk(VideosPerCall))
        {
            var outcome = await SplittingBatchCaller.CallAsync<ChannelFacts>([.. chunk.Select(c => c.ChannelId)],
                dataSource.GetChannelsAsync, f => f.ChannelId, logger, ct);
            var failed = outcome.Failed.ToHashSet(StringComparer.Ordinal);
            foreach (var (id, channelId) in chunk.Where(c => !failed.Contains(c.ChannelId)))
            {
                await ApplyChannelCheckAsync(run, id, outcome.Returned.GetValueOrDefault(channelId), ct);
            }

            if (StoppedShared(run, outcome.StopCode))
            {
                return;
            }
        }
    }

    // The tracker is empty here: the vanish rule saves everything staged, for this channel only, then clears it.
    // A staging failure skips this channel's check (nothing applied, retried next run), never the rest of the run.
    private async Task ApplyChannelCheckAsync(RunState run, Guid cohortChannelId, ChannelFacts? found, CancellationToken ct)
    {
        bool countedUploads;
        try
        {
            countedUploads = found is not null && await StageReturnedChannelAsync(run, cohortChannelId, found, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Tracking could not stage the refresh of cohort channel {CohortChannelId}; check skipped",
                cohortChannelId);
            db.ChangeTracker.Clear();
            return;
        }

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
}
