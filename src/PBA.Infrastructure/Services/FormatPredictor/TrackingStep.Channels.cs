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

        foreach (var chunk in ordered.Chunk(VideosPerCall))
        {
            var (found, code) = await ReadChannelsAsync([.. chunk.Select(c => c.ChannelId)], ct);
            if (StoppedShared(run, PublicChannelErrorCodes.EndsStep(code) ? code : null))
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
