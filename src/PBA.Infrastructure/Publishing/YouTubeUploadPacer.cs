using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Publishing;

/// <summary>
/// Spreads YouTube uploads across days at a deliberate pace rather than racing to empty the queue.
///
/// Since 2026-06-01 videos.insert draws on its own per-project quota bucket: one call per upload,
/// 100 calls a day by default, and a rejected call still spends one. It no longer touches the
/// 10,000-unit pool the analytics polling uses. Overrun still does not fail politely: the API
/// returns quotaExceeded for the REST OF THE DAY, so the video that matters most can be the one
/// that cannot be uploaded. <see cref="YouTubePublishingOptions.DailyUploadBudget"/> sits well
/// under that ceiling, so the budget is a pace PBA chooses, not the quota's limit.
///
/// A day is used up by the uploads already tried on it plus the clips still booked onto it. Both are
/// read from records PBA keeps anyway rather than a spend ledger, which would be a second source of
/// truth that drifts the first time an upload fails, is retried, or is cancelled. Each attempt on
/// record counts. The retry button reuses its record, so repeated retries on one day count once, which
/// is close enough for a budget set far below the quota.
/// </summary>
public sealed class YouTubeUploadPacer(
    IAppDbContext db,
    IOptionsMonitor<YouTubePublishingOptions> options,
    TimeProvider clock) : IUploadPacer
{
    // YouTube's quota day starts at midnight Pacific. Read as UTC-8 (PST) even during daylight
    // saving: that rolls the day over an hour LATE, so a handover near the boundary is charged to
    // the day that is definitely still open rather than being handed an allowance that has not
    // actually reset yet.
    private static readonly TimeSpan PacificOffset = TimeSpan.FromHours(-8);

    public Platform Platform => Platform.YouTube;

    public async Task<DateTimeOffset?> NextHandoverSlotAsync(DateTimeOffset goLiveAt, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (goLiveAt <= now)
            return null;

        var budget = Math.Max(1, options.CurrentValue.DailyUploadBudget);

        var today = PacificDay(now);
        var dayStart = PacificMidnightUtc(today);

        // Small by construction — a campaign is tens of clips — so grouping in memory beats
        // expressing a Pacific-day bucket in SQL.
        var perDay = (await BookedAsync(ct))
            .Select(handoverAt => PacificDay(handoverAt > now ? handoverAt : now))
            .GroupBy(day => day)
            .ToDictionary(g => g.Key, g => g.Count());

        perDay[today] = perDay.GetValueOrDefault(today)
                        + await TriedSinceAsync(dayStart, ct)
                        + await UnrecordedSinceAsync(dayStart, ct);

        // Walk forward a day at a time from today until the go-live moment, taking the first day
        // with room. Earliest-possible is the right bias: the video is private until its publish
        // time either way, and every day of slack is a day for a failed upload to be noticed.
        for (var candidate = now; candidate < goLiveAt; candidate = NextPacificMidnightUtc(candidate))
        {
            var day = PacificDay(candidate);
            if (perDay.GetValueOrDefault(day) >= budget)
                continue;

            var slot = candidate > now ? candidate : now;
            if (slot >= goLiveAt)
                break;

            return slot;
        }

        return null;
    }

    /// <summary>
    /// Clips PBA is still holding, by hand-over time. One that has been tried since its hand-over came
    /// round is left out, because the attempt is counted instead: a failed clip stays Scheduled. One that
    /// is overdue goes out as soon as PBA can send it, so the caller counts it as today's.
    /// </summary>
    private Task<List<DateTimeOffset>> BookedAsync(CancellationToken ct) =>
        db.Contents
            .Where(c => c.PrimaryPlatform == Platform.YouTube
                        && c.Status == ContentStatus.Scheduled
                        && c.HandoverAt != null
                        && !c.IsDeleted
                        && !db.ContentPlatformPublishes.Any(p => p.ContentId == c.Id
                            && p.Platform == Platform.YouTube
                            && p.PublishedAt >= c.HandoverAt))
            .Select(c => c.HandoverAt!.Value)
            .ToListAsync(ct);

    /// <summary>
    /// Uploads with an outcome on record, good or bad: YouTube charges for a rejected call too. Counted
    /// from the publish records because they also cover a clip whose first platform is not YouTube, a
    /// retry on a later day, and a clip deleted since.
    /// </summary>
    private Task<int> TriedSinceAsync(DateTimeOffset dayStart, CancellationToken ct) =>
        db.ContentPlatformPublishes
            .CountAsync(p => p.Platform == Platform.YouTube && p.PublishedAt >= dayStart, ct);

    /// <summary>
    /// Clips handed over during a request with no outcome on record: the upload is still running, or the
    /// caller gave up during it and the outcome was never saved. A clip's outcomes are saved together, so
    /// any record at all means the clip is finished and <see cref="TriedSinceAsync"/> has it.
    /// </summary>
    private async Task<int> UnrecordedSinceAsync(DateTimeOffset dayStart, CancellationToken ct)
    {
        var targets = await db.Contents
            .Where(c => c.ContentType == ContentType.SocialClip
                        && c.Status == ContentStatus.Approved
                        && c.CreatedAt >= dayStart
                        && !db.ContentPlatformPublishes.Any(p => p.ContentId == c.Id))
            .Select(c => c.TargetPlatforms)
            .ToListAsync(ct);

        // In memory because the platforms are a JSON column.
        return targets.Count(platforms => platforms.Contains(Platform.YouTube));
    }

    private static DateOnly PacificDay(DateTimeOffset instant) =>
        DateOnly.FromDateTime(instant.ToUniversalTime().Add(PacificOffset).DateTime);

    /// <summary>The instant the next quota day opens, expressed in UTC.</summary>
    private static DateTimeOffset NextPacificMidnightUtc(DateTimeOffset from) =>
        PacificMidnightUtc(PacificDay(from).AddDays(1));

    private static DateTimeOffset PacificMidnightUtc(DateOnly day) =>
        new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).Subtract(PacificOffset);
}
