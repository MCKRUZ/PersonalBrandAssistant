using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The one writer of (video, day) result rows, and the owner of the deadline and publish-basis arithmetic.
/// A row is written from the reading list it is given, or as Missing once its deadline passes, and only if no
/// row for that day exists yet, tracked or saved. It never saves: the caller's save carries the reading and
/// the row together. A vanish writes no row here; results and disappearances are recorded separately.
/// </summary>
public sealed class VideoSettler(ApplicationDbContext db)
{
    public async Task<int> SettleAsync(CohortVideo video, IReadOnlyCollection<ViewReading> readings, TrackingThresholds t,
        DateTimeOffset now, CancellationToken ct)
    {
        var basis = PublishBasis(video, t);
        var added = 0;
        foreach (var day in new[] { t.EarlyReadingDay, t.ReadingDay })
        {
            // FindAsync sees rows added but not yet saved, as well as the database.
            if (await db.CohortVideoOutcomes.FindAsync([video.Id, day], ct) is not null)
            {
                continue;
            }

            var result = DayReading.Resolve(basis, readings, day, t.LateToleranceDays, now);
            if (result is not null)
            {
                db.CohortVideoOutcomes.Add(Row(video, basis, day, result, t, now));
                added++;
            }
        }

        if (video.Status == VideoTrackingStatus.Tracking
            && await db.CohortVideoOutcomes.FindAsync([video.Id, t.ReadingDay], ct) is not null)
        {
            video.Status = VideoTrackingStatus.Finished;
        }

        return added;
    }

    /// <summary>The publish time every result uses, from SettleBy alone, so a video whose metadata was deleted
    /// still settles on the right dates. Once a stats publish time exists, SettleBy was computed from it.</summary>
    public static DateTimeOffset PublishBasis(CohortVideo video, TrackingThresholds t) =>
        video.SettleBy - TimeSpan.FromDays(t.ReadingDay + t.LateToleranceDays);

    /// <summary>Sets both deadlines from a publish time and returns how far SettleBy moved, as a positive span.</summary>
    public static TimeSpan ApplyDeadlines(CohortVideo video, DateTimeOffset publishedAt, TrackingThresholds t)
    {
        var previous = video.SettleBy;
        video.SettleBy = DayReading.Deadline(publishedAt, t.ReadingDay, t.LateToleranceDays);
        video.EarlySettleBy = DayReading.Deadline(publishedAt, t.EarlyReadingDay, t.LateToleranceDays);
        return (video.SettleBy - previous).Duration();
    }

    private static CohortVideoOutcome Row(CohortVideo video, DateTimeOffset basis, int day, ReadingResult result,
        TrackingThresholds t, DateTimeOffset now)
    {
        var reached = result.Reading is { } reading ? ViewLevels.Reached(reading.Views, t.Levels) : null;
        var epoch = ViewCountEpoch.Classify(basis, day, t.ViewCountEpochs);
        return new CohortVideoOutcome
        {
            CohortVideoId = video.Id, Day = day, SettledAt = now, DueAt = basis + TimeSpan.FromDays(day),
            Status = result.Status, AgeHours = result.AgeHours,
            Level1 = t.Levels[0], Level2 = t.Levels[1], Level3 = t.Levels[2],
            ReachedLevel1 = reached?[0], ReachedLevel2 = reached?[1], ReachedLevel3 = reached?[2],
            EpochStartedOn = epoch.EpochStartedOn, CrossedEpochChange = epoch.CrossedEpochChange,
            LikelyShort = video.LikelyShort, Source = video.Source,
        };
    }
}
