using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

public sealed partial class ExistenceSweepStep
{
    // Gap 8: eligible channels with a stale or missing confirmation or metadata clock, not already checked by
    // tracking this quota day. Oldest due clock first. Past its uploads window the sweep is a channel's only checker.
    private async Task SweepChannelsAsync(SweepState s, CancellationToken ct)
    {
        var today = s.Today;
        var cutoff = s.Cutoff;
        var due = await db.CohortChannels.AsNoTracking()
            .Where(c => c.EnrolledAt != null && c.Status != CohortStatus.Vanished && c.Source == s.Source
                && !db.CohortChannelTracking.Any(t => t.CohortChannelId == c.Id && t.LastChannelCheckOn == today)
                && (c.LastConfirmedAt == null || c.LastConfirmedAt < cutoff
                    || !db.CohortChannelMetadata.Any(m => m.CohortChannelId == c.Id && m.RefreshedAt >= cutoff)))
            .Select(c => new
            {
                c.Id, c.ChannelId, c.LastConfirmedAt,
                MetadataAt = db.CohortChannelMetadata.Where(m => m.CohortChannelId == c.Id).Max(m => (DateTimeOffset?)m.RefreshedAt),
            })
            .ToListAsync(ct);
        var ordered = due.OrderBy(d => Older(d.LastConfirmedAt, d.MetadataAt)).ThenBy(d => d.ChannelId, StringComparer.Ordinal)
            .Select(d => (d.Id, d.ChannelId)).ToList();
        s.ChecksDue += ordered.Count;

        foreach (var chunk in ordered.Chunk(ItemsPerCall))
        {
            var (found, code) = await ReadChannelsAsync([.. chunk.Select(c => c.ChannelId)], ct);
            if (PublicChannelErrorCodes.EndsStep(code))
            {
                s.SharedStop = code;
                logger.LogWarning("Existence sweep Shared work stopped by {Code}", code);
                return;
            }

            if (found is null)
            {
                logger.LogWarning("Existence sweep channel check for {Count} channels failed with {Code}; retried next run",
                    chunk.Length, code);
                continue;
            }

            s.ChecksAnswered += chunk.Length;
            foreach (var (id, channelId) in chunk)
            {
                await CheckChannelAsync(s, id, found.GetValueOrDefault(channelId), ct);
            }
        }
    }

    // Gap 9: null facts with a code on failure. A not-found answer means every requested channel was omitted.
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
            logger.LogError(ex, "Existence sweep could not read {Count} channels", channelIds.Count);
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

    // A returned channel's refresh is staged here and saved by the vanish rule together with its bookkeeping.
    private async Task CheckChannelAsync(SweepState s, Guid cohortChannelId, ChannelFacts? found, CancellationToken ct)
    {
        try
        {
            if (found is not null)
            {
                await StageChannelRefreshAsync(s, cohortChannelId, found, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Existence sweep could not stage the refresh of cohort channel {Id}", cohortChannelId);
            db.ChangeTracker.Clear();
            s.Totals.ChannelSaveFailures++;
            return;
        }

        var outcome = await vanishRule.ApplyAsync(cohortChannelId,
            found is null ? ChannelObservation.Omitted : ChannelObservation.Returned, s.T, s.Now, ct);
        s.Totals.ChannelsSeen += outcome == ChannelCheckOutcome.Seen ? 1 : 0;
        s.Totals.ChannelMissesCounted += outcome is ChannelCheckOutcome.MissCounted or ChannelCheckOutcome.Vanished ? 1 : 0;
        s.Totals.ChannelsVanished += outcome == ChannelCheckOutcome.Vanished ? 1 : 0;
        s.Totals.ChannelSaveFailures += outcome == ChannelCheckOutcome.SaveFailed ? 1 : 0;
    }

    // As enrolment stages a refresh: metadata upsert and one snapshot per quota day. LastConfirmedAt is set by
    // ChannelVanishRule when it applies the Returned observation, in the same save.
    private async Task StageChannelRefreshAsync(SweepState s, Guid cohortChannelId, ChannelFacts found, CancellationToken ct)
    {
        var metadata = await db.CohortChannelMetadata.FindAsync([cohortChannelId], ct);
        if (metadata is null)
        {
            metadata = new CohortChannelMetadata { CohortChannelId = cohortChannelId, UploadsPlaylistId = found.UploadsPlaylistId };
            db.CohortChannelMetadata.Add(metadata);
        }

        metadata.AccountCreatedAt = found.AccountCreatedAt;
        metadata.UploadsPlaylistId = found.UploadsPlaylistId;
        metadata.RefreshedAt = s.Now;
        metadata.Source = s.Source;

        var today = s.Today;
        if (!await db.CohortChannelSnapshots.AnyAsync(x => x.CohortChannelId == cohortChannelId && x.CapturedOn == today, ct))
        {
            db.CohortChannelSnapshots.Add(new CohortChannelSnapshot
            {
                CohortChannelId = cohortChannelId, CapturedOn = today, Subscribers = found.Subscribers,
                VideoCount = found.VideoCount, CapturedAt = s.Now, Source = s.Source,
            });
        }
    }
}
