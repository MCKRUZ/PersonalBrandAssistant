using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The one routine that applies an enrolled channel's existence observation, used by tracking and by the
/// existence sweep. It makes no API call. A counted second miss vanishes the channel and every one of its
/// videos in the same save as the miss, so a channel vanish is all or nothing: on a failed save nothing is
/// applied, no miss is counted and the check day stays unset, so the next run checks again.
/// </summary>
public sealed class ChannelVanishRule(ApplicationDbContext db, ILogger<ChannelVanishRule> logger)
{
    /// <summary>Applies the observation and saves once, including whatever the caller staged for this channel,
    /// then clears the change tracker.</summary>
    public async Task<ChannelCheckOutcome> ApplyAsync(Guid cohortChannelId, ChannelObservation observation, TrackingThresholds t,
        DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            var channel = await db.CohortChannels.FindAsync([cohortChannelId], ct)
                ?? throw new InvalidOperationException($"Cohort channel {cohortChannelId} does not exist.");
            var tracking = await GetOrAddTrackingAsync(channel, now, ct);
            tracking.LastChannelCheckOn = QuotaDay.For(now);
            var outcome = observation == ChannelObservation.Returned
                ? Seen(channel, tracking, now)
                : await MissAsync(channel, tracking, t, now, ct);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            return outcome;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Channel check for cohort channel {CohortChannelId} could not be saved; nothing applied",
                cohortChannelId);
            db.ChangeTracker.Clear();
            return ChannelCheckOutcome.SaveFailed;
        }
    }

    /// <summary>The channel's tracking row, created on its first tracking contact with StartedAt = now. Found
    /// with FindAsync so a row the caller added but has not saved is reused, not duplicated.</summary>
    public async Task<CohortChannelTracking> GetOrAddTrackingAsync(CohortChannel channel, DateTimeOffset now, CancellationToken ct)
    {
        var tracking = await db.CohortChannelTracking.FindAsync([channel.Id], ct);
        if (tracking is not null)
        {
            return tracking;
        }

        tracking = new CohortChannelTracking { CohortChannelId = channel.Id, StartedAt = now, Source = channel.Source };
        db.CohortChannelTracking.Add(tracking);
        return tracking;
    }

    private static ChannelCheckOutcome Seen(CohortChannel channel, CohortChannelTracking tracking, DateTimeOffset now)
    {
        // The API returned the channel: that alone keeps its approved statistics alive. LastMissAt is kept.
        channel.LastConfirmedAt = now;
        tracking.AbsentSince = null;
        tracking.ConsecutiveMisses = 0;
        return ChannelCheckOutcome.Seen;
    }

    private async Task<ChannelCheckOutcome> MissAsync(CohortChannel channel, CohortChannelTracking tracking,
        TrackingThresholds t, DateTimeOffset now, CancellationToken ct)
    {
        tracking.AbsentSince ??= now;
        if (!MissRule.Counts(tracking.LastMissAt, now, t.MinHoursBetweenMisses))
        {
            return ChannelCheckOutcome.MissNotCounted;
        }

        tracking.ConsecutiveMisses++;
        tracking.LastMissAt = now;
        if (!MissRule.Vanishes(tracking.ConsecutiveMisses, t.VanishAfterMisses))
        {
            return ChannelCheckOutcome.MissCounted;
        }

        await VanishAsync(channel, tracking, now, ct);
        return ChannelCheckOutcome.Vanished;
    }

    private async Task VanishAsync(CohortChannel channel, CohortChannelTracking tracking, DateTimeOffset now, CancellationToken ct)
    {
        channel.Status = CohortStatus.Vanished;
        tracking.WindowClosedAt ??= now;
        var videos = await db.CohortVideos
            .Where(v => v.CohortChannelId == channel.Id && v.Status != VideoTrackingStatus.Vanished)
            .ToListAsync(ct);
        foreach (var video in videos)
        {
            video.Status = VideoTrackingStatus.Vanished;
            video.VanishedAt = now;
            video.AbsentSince ??= tracking.AbsentSince;
        }

        logger.LogWarning("Cohort channel {CohortChannelId} vanished after {Misses} counted misses; {Videos} videos marked vanished",
            channel.Id, tracking.ConsecutiveMisses, videos.Count);
    }
}
