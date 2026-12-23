using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Tracking;

/// <summary>
/// The owner's day-N rule (Q9): the first reading at least N days after publishing counts. It is on time
/// below N+1 days, late up to and including N+T days, and missing past that or when none arrives by then.
/// Ages are exact instants, never whole days.
/// </summary>
public static class DayReading
{
    /// <summary>The instant after which day <paramref name="day"/> can no longer be read.</summary>
    public static DateTimeOffset Deadline(DateTimeOffset publishedAt, int day, int lateToleranceDays) =>
        publishedAt + TimeSpan.FromDays(day + lateToleranceDays);

    /// <summary>Returns null while the day is not yet settled.</summary>
    public static ReadingResult? Resolve(
        DateTimeOffset publishedAt,
        IReadOnlyCollection<ViewReading> readings,
        int day,
        int lateToleranceDays,
        DateTimeOffset now)
    {
        var dayStart = TimeSpan.FromDays(day);
        var lateFrom = TimeSpan.FromDays(day + 1);
        var deadline = Deadline(publishedAt, day, lateToleranceDays);

        var first = readings
            .Where(r => r.CapturedAt - publishedAt >= dayStart)
            .MinBy(r => r.CapturedAt);

        if (first is not null)
        {
            if (first.CapturedAt > deadline)
                return Missing;
            var age = first.CapturedAt - publishedAt;
            var status = age < lateFrom ? ReadingStatus.OnTime : ReadingStatus.Late;
            return new ReadingResult(status, first, age.TotalHours);
        }

        return now >= deadline ? Missing : null;
    }

    private static readonly ReadingResult Missing = new(ReadingStatus.Missing, null, null);
}
