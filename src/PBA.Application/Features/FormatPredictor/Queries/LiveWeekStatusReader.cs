using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using static PBA.Application.Features.FormatPredictor.Queries.LiveWeekProjection;

namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>
/// The live-week block (plan slice 6, section 5.2): for each of the last seven quota days of the active source, the
/// ledger's use and outcomes, the pass record's step endings and refusals, return rates, the discovery funnel, and
/// the day's verdict (<see cref="LiveDayVerdict"/>). A day is shown against the budgets its own latest pass ran
/// under, so the ramp's smaller budgets show as they were. Reads only; calls no data source.
/// </summary>
public static class LiveWeekStatusReader
{
    public const string Label =
        "PBA's own counts, from its own quota ledger and pass record. Not YouTube figures.";

    public const string Point1Note =
        "Point 1 (Google's own count of the project's shared-pool use, under 10,000 a day) is not in this report: " +
        "only the Cloud Console shows it, and it covers publishing and analytics as well.";

    // The owner's steps run first and are listed first, beside the study's; LiveDayVerdict judges only the study's.
    private static readonly string[] StepOrder =
    [
        CollectorStepNames.OwnerTracking, CollectorStepNames.OwnerExistenceSweep, CollectorStepNames.OwnerScoring,
        CollectorStepNames.Discovery, CollectorStepNames.Tracking, CollectorStepNames.ExistenceSweep,
        CollectorStepNames.Enrolment, CollectorStepNames.Labelling,
    ];

    public static async Task<LiveWeekDto> ReadAsync(IAppDbContext db, FormatPredictorSettingsView s, DataSource source,
        CancellationToken ct)
    {
        var days = s.LiveWeek.Days;
        var (first, last, start) = (days[0].Day, days[^1].Day, days[0].Start);
        var ledger = await db.QuotaLedgerEntries.AsNoTracking()
            .Where(e => e.Source == source && e.QuotaDay >= first && e.QuotaDay <= last)
            .Select(e => new LedgerFact(e.QuotaDay, e.Bucket, e.Method, e.Units, e.Outcome, e.Step, e.Requested, e.Returned))
            .ToListAsync(ct);
        var passes = await db.CollectorPassRuns.AsNoTracking()
            .Where(p => p.Source == source && p.QuotaDay >= first && p.QuotaDay <= last)
            .ToListAsync(ct);
        var passIds = passes.Select(p => p.Id).ToList();
        var steps = await db.CollectorStepRuns.AsNoTracking()
            .Where(r => passIds.Contains(r.CollectorPassRunId))
            .ToListAsync(ct);
        var refusals = await db.CollectorRetentionRefusals.AsNoTracking()
            .Where(r => r.Source == source && r.QuotaDay >= first && r.QuotaDay <= last)
            .ToDictionaryAsync(r => r.QuotaDay, r => r.Count, ct);
        var funnel = await db.CohortChannels.AsNoTracking()
            .Where(c => c.Source == source && (c.FirstFoundAt >= start || c.EnrolledAt >= start))
            .Select(c => new FunnelRow(c.FirstFoundAt, c.EnrolledAt))
            .ToListAsync(ct);

        var tracked = await db.CohortChannelTracking.AsNoTracking()
            .CountAsync(t => t.Source == source && t.WindowClosedAt == null, ct);
        var end = days[^1].End;
        var windows = await db.CohortChannelTracking.AsNoTracking()
            .Where(t => t.Source == source && t.StartedAt < end && (t.WindowClosedAt == null || t.WindowClosedAt > start))
            .Select(t => new TrackingWindow(t.StartedAt, t.WindowClosedAt))
            .ToListAsync(ct);
        var trackedVideos = await db.CohortVideos.AsNoTracking()
            .CountAsync(v => v.Source == source && v.Status != VideoTrackingStatus.Vanished, ct);
        var enrolled = funnel.Count(f => f.EnrolledAt >= start);

        var dayDtos = days.Select(w => Day(w, s, ledger, passes, steps, refusals.GetValueOrDefault(w.Day), funnel)).ToList();
        var projection = Build(ledger, tracked, TrackedChannelDays(days, ledger, windows), trackedVideos, enrolled,
            s.Tracking.ExistenceRecheckDays);
        return new LiveWeekDto(Label, Point1Note, dayDtos, projection);
    }

    private static LiveDayDto Day(QuotaDayWindow w, FormatPredictorSettingsView s, IReadOnlyList<LedgerFact> ledger,
        IReadOnlyList<CollectorPassRun> passes, IReadOnlyList<CollectorStepRun> steps, int refusals,
        IReadOnlyList<FunnelRow> funnel)
    {
        var rows = ledger.Where(r => r.Day == w.Day).ToList();
        var dayPasses = passes.Where(p => p.QuotaDay == w.Day).ToList();
        var stepDtos = Steps(dayPasses, steps);
        var searches = rows.Count(r => r.Method == QuotaLedgerMethods.Search && r.Outcome == QuotaCallOutcome.Succeeded);
        var failing = LiveDayVerdict.FailingPoints(rows.Any(r => r.Outcome == QuotaCallOutcome.QuotaExceeded),
            dayPasses.Count, refusals, stepDtos, searches);

        return new LiveDayDto(w.Day, Buckets(rows, Budgets(dayPasses, s), s.LiveWeek), Calls(rows), dayPasses.Count, refusals,
            stepDtos, ReturnRate(rows, QuotaLedgerMethods.VideoStats), ReturnRate(rows, QuotaLedgerMethods.VideoDetails),
            searches,
            rows.Where(r => r.Method == QuotaLedgerMethods.Search).Sum(r => r.Returned ?? 0),
            funnel.Count(f => f.FirstFoundAt >= w.Start && f.FirstFoundAt < w.End),
            funnel.Count(f => f.EnrolledAt >= w.Start && f.EnrolledAt < w.End),
            failing.Count == 0, failing);
    }

    // Each step's last ending is the one from the latest attempt that ran it: a rerun runs only unfinished steps.
    private static IReadOnlyList<LiveStepDto> Steps(IReadOnlyList<CollectorPassRun> dayPasses, IReadOnlyList<CollectorStepRun> steps)
    {
        var attemptOf = dayPasses.ToDictionary(p => p.Id, p => p.Attempt);
        return [.. steps.Where(r => attemptOf.ContainsKey(r.CollectorPassRunId))
            .GroupBy(r => r.Step, StringComparer.Ordinal)
            .OrderBy(g => Array.IndexOf(StepOrder, g.Key) is var i and >= 0 ? i : StepOrder.Length)
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var latest = g.OrderByDescending(r => attemptOf[r.CollectorPassRunId]).First();
                return new LiveStepDto(g.Key, latest.Ending, latest.Due, latest.Done, g.Sum(r => r.Refusals),
                    g.GroupBy(r => r.Ending, StringComparer.Ordinal).ToDictionary(e => e.Key, e => e.Count(), StringComparer.Ordinal));
            })];
    }

    private static IReadOnlyList<LiveBucketUseDto> Buckets(IReadOnlyList<LedgerFact> rows,
        IReadOnlyDictionary<QuotaBucket, int> budgets, LiveWeekSettingsView limits) =>
    [
        .. Enum.GetValues<QuotaBucket>().Select(b => new LiveBucketUseDto(b, rows.Where(r => r.Bucket == b).Sum(r => r.Units),
            budgets[b], b switch
            {
                QuotaBucket.Shared => limits.SharedGoogleLimit,
                QuotaBucket.Search => limits.SearchGoogleLimit,
                QuotaBucket.BatchGetStats => limits.BatchGetStatsGoogleLimit,
                _ => throw new ArgumentOutOfRangeException(nameof(b), b, "Unknown quota bucket."),
            })),
    ];

    // The latest pass's own snapshot, so a ramp day shows the budget it ran under; today's settings when none ran.
    private static IReadOnlyDictionary<QuotaBucket, int> Budgets(IReadOnlyList<CollectorPassRun> dayPasses, FormatPredictorSettingsView s)
    {
        var snapshot = dayPasses.OrderByDescending(p => p.Attempt).FirstOrDefault()?.Settings;
        int Read(string key, int fallback) =>
            snapshot is not null && snapshot.TryGetValue(key, out var v)
            && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

        return new Dictionary<QuotaBucket, int>
        {
            [QuotaBucket.Shared] = Read(CollectorSettingsKeys.SharedDailyUnits, s.SharedDailyUnits),
            [QuotaBucket.Search] = Read(CollectorSettingsKeys.SearchDailyCalls, s.SearchDailyCalls),
            [QuotaBucket.BatchGetStats] = Read(CollectorSettingsKeys.BatchGetStatsDailyCalls, s.BatchGetStatsDailyCalls),
        };
    }

    private static LiveCallsDto Calls(IReadOnlyList<LedgerFact> rows)
    {
        int Of(QuotaCallOutcome o) => rows.Count(r => r.Outcome == o);
        return new LiveCallsDto(Of(QuotaCallOutcome.Succeeded), Of(QuotaCallOutcome.Failed), Of(QuotaCallOutcome.QuotaExceeded),
            Of(QuotaCallOutcome.RateLimited), Of(QuotaCallOutcome.Reserved));
    }

    // Distinct requested IDs that came back, over those asked for, across the day's answered calls of one method.
    private static double? ReturnRate(IReadOnlyList<LedgerFact> rows, string method)
    {
        var answered = rows.Where(r => r.Method == method && r.Requested is > 0 && r.Returned is not null).ToList();
        return answered.Count == 0 ? null : (double)answered.Sum(r => r.Returned!.Value) / answered.Sum(r => r.Requested!.Value);
    }

    // Each measured day's own tracked channels, summed: the cohort grows during the week, so dividing every day's
    // cost by today's count would put the full-scale figure low.
    private static int TrackedChannelDays(IReadOnlyList<QuotaDayWindow> days, IReadOnlyList<LedgerFact> ledger,
        IReadOnlyList<TrackingWindow> windows)
    {
        var measured = ledger.Where(r => r.Step == CollectorStepNames.Tracking).Select(r => r.Day).ToHashSet();
        return days.Where(w => measured.Contains(w.Day))
            .Sum(w => windows.Count(t => t.StartedAt < w.End && (t.ClosedAt is null || t.ClosedAt > w.Start)));
    }

    private sealed record FunnelRow(DateTimeOffset FirstFoundAt, DateTimeOffset? EnrolledAt);

    private sealed record TrackingWindow(DateTimeOffset StartedAt, DateTimeOffset? ClosedAt);
}
