using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>
/// The status report's tracking block, for the active source. The existence backlog restates the selection of
/// ExistenceSweepStep (Infrastructure, which this layer cannot call): the same cutoff (now minus
/// ExistenceRecheckDays, due when strictly older), channel eligibility and per-clock clauses, except that videos
/// of every non-vanished status count, absent or not, so work the sweep leaves to tracking stays visible.
/// StatusBacklogMatchesSweepTests keeps the two from drifting; change both together.
/// </summary>
internal static class TrackingStatusReader
{
    public static async Task<TrackingStatusDto> ReadAsync(IAppDbContext db, FormatPredictorSettingsView s, DataSource source,
        CancellationToken ct)
    {
        var videos = await VideosAsync(db, source, ct);
        var outcomes = await OutcomesAsync(db, s, source, ct);
        var health = await HealthAsync(db, s, source, ct);
        var backlog = await BacklogAsync(db, s, source, ct);
        return new TrackingStatusDto(videos, outcomes, health.PendingConfirmChecks, health.ExistsButNoStats,
            health.PoorCoverageChannels, health.PublishTimeMismatches, health.ChannelTrackingOpen, health.ChannelTrackingClosed,
            backlog);
    }

    private static async Task<TrackedVideosDto> VideosAsync(IAppDbContext db, DataSource source, CancellationToken ct)
    {
        var mine = db.CohortVideos.AsNoTracking().Where(v => v.Source == source);
        var byStatus = await mine
            .GroupBy(v => v.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);
        var reappeared = await mine.CountAsync(v => v.ReappearedAt != null, ct);
        return new TrackedVideosDto(byStatus.GetValueOrDefault(VideoTrackingStatus.Tracking),
            byStatus.GetValueOrDefault(VideoTrackingStatus.Finished), byStatus.GetValueOrDefault(VideoTrackingStatus.Vanished),
            reappeared);
    }

    /// <summary>One row per reading day and status, zero included, ordered by day then status value.</summary>
    private static async Task<IReadOnlyList<OutcomeCountDto>> OutcomesAsync(IAppDbContext db, FormatPredictorSettingsView s,
        DataSource source, CancellationToken ct)
    {
        var counts = await db.CohortVideoOutcomes.AsNoTracking()
            .Where(o => o.Source == source)
            .GroupBy(o => new { o.Day, o.Status })
            .Select(g => new { g.Key.Day, g.Key.Status, Count = g.Count() })
            .ToListAsync(ct);
        int[] days = [s.Tracking.EarlyReadingDay, s.Tracking.ReadingDay];
        var statuses = Enum.GetValues<ReadingStatus>().OrderBy(x => (int)x).ToList();
        return [.. days.SelectMany(day => statuses.Select(status => new OutcomeCountDto(day, status,
            counts.Where(c => c.Day == day && c.Status == status).Sum(c => c.Count))))];
    }

    private static async Task<Health> HealthAsync(IAppDbContext db, FormatPredictorSettingsView s, DataSource source,
        CancellationToken ct)
    {
        var today = s.CurrentQuotaDay;
        var dayStart = s.QuotaDayStartedAt;
        var metadata = db.CohortVideoMetadata;
        var videos = db.CohortVideos.AsNoTracking().Where(v => v.Source == source);
        var tracking = db.CohortChannelTracking.AsNoTracking().Where(t => t.Source == source);

        var pending = await videos.CountAsync(v => v.AbsentSince != null && v.Status != VideoTrackingStatus.Vanished
            && v.LastConfirmCheckOn != today, ct);
        // Registered today means confirmed by details with no stats read yet; that is expected, not a gap.
        var noStats = await videos.CountAsync(v => v.Status != VideoTrackingStatus.Vanished && v.LastConfirmedAt != null
            && v.FirstSeenAt < dayStart && !metadata.Any(m => m.CohortVideoId == v.Id), ct);
        var poorCoverage = await tracking.CountAsync(
            t => 2 * t.UploadsChecksFailed > t.UploadsChecksSucceeded + t.UploadsChecksFailed, ct);
        var mismatches = await videos.CountAsync(v => v.PublishTimeMismatch, ct);
        var open = await tracking.CountAsync(t => t.WindowClosedAt == null, ct);
        var closed = await tracking.CountAsync(t => t.WindowClosedAt != null, ct);
        return new Health(pending, noStats, poorCoverage, mismatches, open, closed);
    }

    private static async Task<ExistenceBacklogDto> BacklogAsync(IAppDbContext db, FormatPredictorSettingsView s,
        DataSource source, CancellationToken ct)
    {
        var cutoff = s.Now.AddDays(-s.Tracking.ExistenceRecheckDays);
        var (confirmation, metadata) = await VideoStatsBacklogAsync(db, s.CurrentQuotaDay, cutoff, source, ct);
        var (flags, text) = await VideoDetailsBacklogAsync(db, cutoff, source, ct);
        var (channelConfirmation, channelMetadata) = await ChannelBacklogAsync(db, s.CurrentQuotaDay, cutoff, source, ct);
        return new ExistenceBacklogDto(confirmation, metadata, flags, text, channelConfirmation, channelMetadata);
    }

    /// <summary>Mirrors the sweep's stats selection (tracked and finished videos alike), minus its not-absent filter:
    /// an absent video is still overdue, though its confirm check is tracking's.</summary>
    private static async Task<(int Confirmation, int Metadata)> VideoStatsBacklogAsync(IAppDbContext db, DateOnly today,
        DateTimeOffset cutoff, DataSource source, CancellationToken ct)
    {
        var snapshots = db.CohortVideoSnapshots;
        var metadata = db.CohortVideoMetadata;
        var due = SweptVideos(db, source).Where(v => !snapshots.Any(x => x.CohortVideoId == v.Id && x.CapturedOn == today));
        var confirmation = await due.CountAsync(v => (v.LastConfirmedAt ?? v.FirstSeenAt) < cutoff, ct);
        var stale = await due.CountAsync(v => (!metadata.Any(m => m.CohortVideoId == v.Id) && v.FirstSeenAt < cutoff)
            || metadata.Any(m => m.CohortVideoId == v.Id && m.RefreshedAt < cutoff), ct);
        return (confirmation, stale);
    }

    /// <summary>Mirrors the sweep's details selection: only videos with a flags row, flags and text by own clock.</summary>
    private static async Task<(int Flags, int Text)> VideoDetailsBacklogAsync(IAppDbContext db, DateTimeOffset cutoff,
        DataSource source, CancellationToken ct)
    {
        var flags = db.CohortVideoFlags;
        var text = db.CohortVideoText;
        var withFlags = SweptVideos(db, source).Where(v => flags.Any(f => f.CohortVideoId == v.Id));
        var staleFlags = await withFlags.CountAsync(v => flags.Any(f => f.CohortVideoId == v.Id && f.RefreshedAt < cutoff), ct);
        var staleText = await withFlags.CountAsync(v => !text.Any(t => t.CohortVideoId == v.Id && t.RefreshedAt >= cutoff), ct);
        return (staleFlags, staleText);
    }

    /// <summary>Mirrors the sweep's channel selection, including the skip for channels tracking checked today.</summary>
    private static async Task<(int Confirmation, int Metadata)> ChannelBacklogAsync(IAppDbContext db, DateOnly today,
        DateTimeOffset cutoff, DataSource source, CancellationToken ct)
    {
        var tracking = db.CohortChannelTracking;
        var metadata = db.CohortChannelMetadata;
        var due = EligibleChannels(db, source)
            .Where(c => !tracking.Any(t => t.CohortChannelId == c.Id && t.LastChannelCheckOn == today));
        var confirmation = await due.CountAsync(c => c.LastConfirmedAt == null || c.LastConfirmedAt < cutoff, ct);
        var stale = await due.CountAsync(c => !metadata.Any(m => m.CohortChannelId == c.Id && m.RefreshedAt >= cutoff), ct);
        return (confirmation, stale);
    }

    private static IQueryable<CohortChannel> EligibleChannels(IAppDbContext db, DataSource source) =>
        db.CohortChannels.AsNoTracking()
            .Where(c => c.EnrolledAt != null && c.Status != CohortStatus.Vanished && c.Source == source);

    private static IQueryable<CohortVideo> SweptVideos(IAppDbContext db, DataSource source)
    {
        var channels = EligibleChannels(db, source).Select(c => c.Id);
        return db.CohortVideos.AsNoTracking()
            .Where(v => v.Status != VideoTrackingStatus.Vanished && v.Source == source && channels.Contains(v.CohortChannelId));
    }

    private sealed record Health(int PendingConfirmChecks, int ExistsButNoStats, int PoorCoverageChannels,
        int PublishTimeMismatches, int ChannelTrackingOpen, int ChannelTrackingClosed);
}
