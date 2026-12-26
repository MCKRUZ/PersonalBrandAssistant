using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// One enrolled channel's result (slice 5 plan section 3), as a pure function. The rules run in a fixed order
/// and every channel lands in exactly one outcome:
/// 1. still running (enrolled under ResultDueDays ago) or overdue (older, but its window is open or a window
///    video has no day-14 row);
/// 2. a vanish during the window closes it early, and such a channel is never left out as poorly watched;
/// 3. poorly watched: successful uploads checks cover under PoorCoverageShare of the days its window was open;
/// 4. crossed a view-count change: its whole span, enrolment to result, touches an epoch boundary;
/// 5. no window videos: failure;
/// 6. each window video's day-14 row is settled (reached or not) or missing;
/// 7. missing videos over MissingShareLimit of the window videos: missing;
/// 8. otherwise a success when at least half of its settled videos reached the level (Q10).
/// </summary>
public static class ChannelOutcomeRule
{
    public static ChannelResult Evaluate(ChannelResultFacts facts, OutcomeSettings settings, DateTimeOffset now)
    {
        var epoch = ViewCountEpoch.Classify(facts.EnrolledAt, settings.ResultDueDays, settings.ViewCountEpochs);
        var vanishedInWindow = facts.Status == CohortStatus.Vanished
            && facts.WindowClosedAt < facts.EnrolledAt.AddDays(settings.WindowDays);
        var isQuitter = (facts.UploadsSeenAtEnrolment ?? 0) + facts.Videos.Count < OutcomeSettings.QuitterUploads;
        var readings = facts.Videos.Select(v => Classify(v, settings)).ToList();
        ChannelResult Result(ChannelOutcome outcome) => new(outcome, isQuitter, facts.Videos.Count,
            readings.Count(r => r.Reached is null), readings.Count(r => r.LevelNotStored), epoch.EpochStartedOn,
            Length(readings), vanishedInWindow, facts.UploadsSeenAtEnrolment is null);

        if (now < facts.EnrolledAt.AddDays(settings.ResultDueDays))
        {
            return Result(ChannelOutcome.StillRunning);
        }

        if (facts.WindowClosedAt is null || facts.Videos.Any(v => v.Reading is null))
        {
            return Result(ChannelOutcome.Overdue);
        }

        if (!vanishedInWindow && PoorlyWatched(facts, settings))
        {
            return Result(ChannelOutcome.PoorlyWatched);
        }

        if (epoch.CrossedEpochChange)
        {
            return Result(ChannelOutcome.CrossedViewCountChange);
        }

        if (facts.Videos.Count == 0)
        {
            return Result(ChannelOutcome.Failure);
        }

        var missing = readings.Count(r => r.Reached is null);
        if (missing > settings.MissingShareLimit * facts.Videos.Count)
        {
            return Result(ChannelOutcome.Missing);
        }

        var settled = readings.Where(r => r.Reached is not null).ToList();
        return Result(2 * settled.Count(r => r.Reached == true) >= settled.Count ? ChannelOutcome.Success : ChannelOutcome.Failure);
    }

    // The window ends at the earlier of WindowClosedAt and EnrolledAt + window days. No coverage row means no checks.
    private static bool PoorlyWatched(ChannelResultFacts facts, OutcomeSettings settings)
    {
        var windowEnd = facts.EnrolledAt.AddDays(settings.WindowDays);
        if (facts.WindowClosedAt < windowEnd)
        {
            windowEnd = facts.WindowClosedAt.Value;
        }

        var daysOpen = (windowEnd - facts.EnrolledAt).TotalDays;
        return daysOpen > 0 && facts.UploadsChecksSucceeded < settings.PoorCoverageShare * daysOpen;
    }

    private static VideoReading Classify(WindowVideoFacts video, OutcomeSettings settings)
    {
        if (video.Reading is not { } row)
        {
            return new VideoReading(null, false, null);
        }

        var settledStatus = row.Status == ReadingStatus.OnTime || (row.Status == ReadingStatus.Late && !settings.OnTimeOnly);
        if (settledStatus)
        {
            var index = IndexOf(row.Levels, settings.Level);
            var reached = index < 0 ? null : row.Reached[index];
            return new VideoReading(reached, index < 0, row.LikelyShort);
        }

        // Removed or made private before day 14: settled as not reaching. DueAt, because a vanished video's
        // metadata, publish time included, is deleted at once.
        var removedBeforeDue = row.Status == ReadingStatus.Missing && video.VanishedAt is not null
            && video.AbsentSince <= row.DueAt;
        return new VideoReading(removedBeforeDue ? false : null, false, row.LikelyShort);
    }

    private static int IndexOf(IReadOnlyList<long> levels, long level)
    {
        for (var i = 0; i < levels.Count; i++)
        {
            if (levels[i] == level)
            {
                return i;
            }
        }

        return -1;
    }

    private static ChannelLength Length(IReadOnlyList<VideoReading> readings)
    {
        if (readings.Count == 0)
        {
            return ChannelLength.PostedNothing;
        }

        var settled = readings.Where(r => r.Reached is not null).ToList();
        var (shorts, longs) = (settled.Count(r => r.LikelyShort == true), settled.Count(r => r.LikelyShort == false));
        var unknown = settled.Count - shorts - longs;
        return 2 * unknown > settled.Count || settled.Count == 0 ? ChannelLength.Unknown
            : 2 * shorts > settled.Count ? ChannelLength.Shorts
            : 2 * longs > settled.Count ? ChannelLength.Long
            : ChannelLength.Mixed;
    }

    // Reached is null for a missing reading; LevelNotStored marks a settled row without the asked level.
    private sealed record VideoReading(bool? Reached, bool LevelNotStored, bool? LikelyShort);
}
