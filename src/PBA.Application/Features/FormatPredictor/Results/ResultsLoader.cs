using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// Reads the active source for the results page (plan section 5): every found channel with its coverage row and
/// latest decision; enrolled channels' window videos with their day-14 rows; the configured labeller version's
/// labels. Every query filters on the source, so fixture and live data never mix. Enrolled means EnrolledAt set,
/// so a channel that vanished after enrolment stays in its rate.
/// </summary>
public static class ResultsLoader
{
    public static async Task<LoadedCohort> LoadAsync(IAppDbContext db, DataSource source, int readingDay,
        string labellerVersion, CancellationToken ct)
    {
        var channels = await LoadChannelsAsync(db, source, ct);
        var rejections = await LoadRejectionsAsync(db, source, ct);
        var videos = await LoadVideosAsync(db, source, readingDay, ct);
        var withChannels = channels.Select(c => c.FormatId).Distinct().ToList();
        var formats = await db.FormatDefinitions.AsNoTracking()
            .Where(f => f.IsActive || withChannels.Contains(f.Id))
            .OrderBy(f => f.Key)
            .ToListAsync(ct);

        var loaded = channels.Select(c => c with
        {
            Rejection = c.Status == CohortStatus.Rejected ? rejections.GetValueOrDefault(c.Id, RejectionBucket.Unclassified) : null,
            Videos = c.EnrolledAt is null ? [] : [.. videos[c.Id]],
        }).ToList();
        return new LoadedCohort(formats, loaded, await LoadStoredLevelsAsync(db, source, ct),
            await LoadLabelsAsync(db, source, labellerVersion, ct));
    }

    private static async Task<List<LoadedChannel>> LoadChannelsAsync(IAppDbContext db, DataSource source, CancellationToken ct)
    {
        var rows = await (
                from c in db.CohortChannels.AsNoTracking()
                where c.Source == source
                join t in db.CohortChannelTracking.AsNoTracking() on c.Id equals t.CohortChannelId into ts
                from t in ts.DefaultIfEmpty()
                select new
                {
                    c.Id, c.StratumFormatId, c.Status, c.FirstFoundAt, c.EnrolledAt, c.AgeAtEnrolmentDays,
                    c.UploadsSeenAtEnrolment, c.UploadsPerWeekAtEnrolment,
                    WindowClosedAt = t == null ? null : t.WindowClosedAt,
                    Checks = t == null ? 0 : t.UploadsChecksSucceeded,
                })
            .ToListAsync(ct);
        return [.. rows.Select(r => new LoadedChannel(r.Id, r.StratumFormatId, r.Status, r.FirstFoundAt, r.EnrolledAt,
            r.AgeAtEnrolmentDays, r.UploadsSeenAtEnrolment, r.UploadsPerWeekAtEnrolment, null, r.WindowClosedAt, r.Checks, []))];
    }

    // The label needs the stored reasons, so rejected channels' decisions are read and the latest is labelled here.
    private static async Task<Dictionary<Guid, RejectionBucket>> LoadRejectionsAsync(IAppDbContext db, DataSource source,
        CancellationToken ct)
    {
        var decisions = await db.EnrolmentDecisions.AsNoTracking()
            .Where(d => db.CohortChannels.Any(c => c.Id == d.CohortChannelId && c.Source == source && c.Status == CohortStatus.Rejected))
            .ToListAsync(ct);
        return decisions
            .GroupBy(d => d.CohortChannelId)
            .ToDictionary(g => g.Key,
                g => RejectionClassifier.Classify(g.OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id).First()));
    }

    // Only the day-14 row joins: the early reading lives in the same table under another day.
    private static async Task<ILookup<Guid, WindowVideoFacts>> LoadVideosAsync(IAppDbContext db, DataSource source, int readingDay,
        CancellationToken ct)
    {
        var rows = await (
                from v in db.CohortVideos.AsNoTracking()
                join c in db.CohortChannels.AsNoTracking() on v.CohortChannelId equals c.Id
                where c.Source == source && v.Source == source && c.EnrolledAt != null
                join o in db.CohortVideoOutcomes.AsNoTracking().Where(o => o.Day == readingDay) on v.Id equals o.CohortVideoId into os
                from o in os.DefaultIfEmpty()
                select new { v.CohortChannelId, v.VanishedAt, v.AbsentSince, Row = o })
            .ToListAsync(ct);
        return rows.ToLookup(r => r.CohortChannelId, r => new WindowVideoFacts(
            r.Row is null ? null : new DayFourteenRow(r.Row.Status, r.Row.DueAt,
                [r.Row.Level1, r.Row.Level2, r.Row.Level3], [r.Row.ReachedLevel1, r.Row.ReachedLevel2, r.Row.ReachedLevel3],
                r.Row.LikelyShort),
            r.VanishedAt, r.AbsentSince));
    }

    private static async Task<IReadOnlyList<long>> LoadStoredLevelsAsync(IAppDbContext db, DataSource source, CancellationToken ct)
    {
        var sets = await db.CohortVideoOutcomes.AsNoTracking().Where(o => o.Source == source)
            .Select(o => new { o.Level1, o.Level2, o.Level3 }).Distinct().ToListAsync(ct);
        return [.. sets.SelectMany(s => new[] { s.Level1, s.Level2, s.Level3 }).Distinct().Order()];
    }

    private static async Task<LoadedLabels> LoadLabelsAsync(IAppDbContext db, DataSource source, string version,
        CancellationToken ct)
    {
        var record = await db.LabellerVersionRecords.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Source == source && r.LabellerVersion == version, ct);
        var labels = await (
                from l in db.VideoLabels.AsNoTracking()
                where l.Source == source && l.LabellerVersion == version && l.LabelledAt != null
                join v in db.CohortVideos.AsNoTracking() on l.CohortVideoId equals v.Id
                select new { v.CohortChannelId, l.FormatDefinitionId, l.IsNoneOfThese })
            .ToListAsync(ct);
        return new LoadedLabels(version, record,
            labels.ToLookup(l => l.CohortChannelId, l => l.IsNoneOfThese ? null : l.FormatDefinitionId));
    }
}
