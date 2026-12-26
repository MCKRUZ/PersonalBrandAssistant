using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// The day-7 and day-14 results are the headline numbers. These cases pin the owner's rule (Q9): the first
// reading at least N days old counts, on time until N+1 days, late until N+2, missing after that.
public class DayReadingTests
{
    private static readonly DateTimeOffset P = new(2027, 1, 4, 15, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);
    private const int Tolerance = 2;

    private static TimeSpan D(int days, int hours = 0, int minutes = 0) => new(days, hours, minutes, 0);

    private static ViewReading[] Readings(DateTimeOffset publish, params TimeSpan[] ages) =>
        ages.Select(a => new ViewReading(publish + a, (long)a.TotalMinutes)).ToArray();

    public static TheoryData<string, TimeSpan[], TimeSpan, ReadingStatus?, TimeSpan?> Day14Cases => new()
    {
        { "exactly 14 days", [D(13), D(14)], D(14), ReadingStatus.OnTime, D(14) },
        { "14 days plus offset", [D(13, 9, 30), D(14, 9, 30)], D(14, 9, 30), ReadingStatus.OnTime, D(14, 9, 30) },
        { "one tick under 15", [D(13), D(15) - Tick], D(15) - Tick, ReadingStatus.OnTime, D(15) - Tick },
        { "exactly 15 days", [D(13), D(15)], D(15), ReadingStatus.Late, D(15) },
        { "one skipped day", [D(13, 20), D(15, 20)], D(15, 20), ReadingStatus.Late, D(15, 20) },
        { "exactly 16 days", [D(13), D(16)], D(16), ReadingStatus.Late, D(16) },
        { "a hair past 16", [D(13), D(16) + Tick], D(16) + Tick, ReadingStatus.Missing, null },
        { "two skipped days", [D(13, 20), D(16, 20)], D(16, 20), ReadingStatus.Missing, null },
        { "no reading, mid-window", [D(13)], D(15), null, null },
        { "no reading, tick before deadline", [D(13)], D(16) - Tick, null, null },
        { "no reading, at deadline", [D(13)], D(16), ReadingStatus.Missing, null },
        { "no reading at all, past deadline", [], D(16) + Tick, ReadingStatus.Missing, null },
        { "readings stop at day 10, before deadline", [D(8), D(9), D(10)], D(12), null, null },
        { "readings stop at day 10, past deadline", [D(8), D(9), D(10)], D(17), ReadingStatus.Missing, null },
        { "found after deadline", [D(17)], D(17), ReadingStatus.Missing, null },
        { "earliest qualifying reading wins", [D(14, 2), D(15, 2)], D(15, 2), ReadingStatus.OnTime, D(14, 2) },
        { "only pre-day readings", [D(13, 23, 59)], D(13, 23, 59), null, null },
    };

    public static TheoryData<string, TimeSpan[], TimeSpan, ReadingStatus?, TimeSpan?> Day7Cases => new()
    {
        { "on time with offset", [D(6, 3), D(7, 3)], D(7, 3), ReadingStatus.OnTime, D(7, 3) },
        { "exactly 8 days", [D(6), D(8)], D(8), ReadingStatus.Late, D(8) },
        { "one skipped day", [D(6, 3), D(8, 3)], D(8, 3), ReadingStatus.Late, D(8, 3) },
        { "exactly 9 days", [D(6), D(9)], D(9), ReadingStatus.Late, D(9) },
        { "a hair past 9", [D(6), D(9) + Tick], D(9) + Tick, ReadingStatus.Missing, null },
        { "no reading, tick before deadline", [D(6)], D(9) - Tick, null, null },
        { "no reading, at deadline", [D(6)], D(9), ReadingStatus.Missing, null },
        { "nothing yet", [], D(7), null, null },
    };

    [Theory]
    [MemberData(nameof(Day14Cases))]
    public void DayReading_Resolve_Day14Table_MatchesOwnerRuleQ9(
        string name, TimeSpan[] ages, TimeSpan nowAge, ReadingStatus? expected, TimeSpan? chosenAge) =>
        AssertCase(name, 14, ages, nowAge, expected, chosenAge);

    [Theory]
    [MemberData(nameof(Day7Cases))]
    public void DayReading_Resolve_Day7Table_SameRuleShifted(
        string name, TimeSpan[] ages, TimeSpan nowAge, ReadingStatus? expected, TimeSpan? chosenAge) =>
        AssertCase(name, 7, ages, nowAge, expected, chosenAge);

    private static void AssertCase(
        string name, int day, TimeSpan[] ages, TimeSpan nowAge, ReadingStatus? expected, TimeSpan? chosenAge)
    {
        var result = DayReading.Resolve(P, Readings(P, ages), day, Tolerance, P + nowAge);

        if (expected is null)
        {
            Assert.True(result is null, name);
            return;
        }

        Assert.NotNull(result);
        Assert.True(expected == result.Status, name);
        if (expected == ReadingStatus.Missing)
        {
            Assert.Null(result.Reading);
            Assert.Null(result.AgeHours);
            return;
        }

        Assert.Equal(P + chosenAge!.Value, result.Reading!.CapturedAt);
        Assert.Equal((long)chosenAge.Value.TotalMinutes, result.Reading.Views);
        Assert.Equal(chosenAge.Value.TotalHours, result.AgeHours);
    }

    [Fact]
    public void DayReading_Resolve_DaylightSavingFallBack_LateWithNoSkippedDay()
    {
        var publish = new DateTimeOffset(2026, 10, 17, 17, 30, 0, TimeSpan.Zero);
        ViewReading[] utc =
        [
            new(new DateTimeOffset(2026, 10, 30, 17, 0, 0, TimeSpan.Zero), 1),
            new(new DateTimeOffset(2026, 10, 31, 17, 0, 0, TimeSpan.Zero), 2),
            new(new DateTimeOffset(2026, 11, 1, 18, 0, 0, TimeSpan.Zero), 3),
        ];
        var now = new DateTimeOffset(2026, 11, 1, 18, 0, 0, TimeSpan.Zero);

        var result = DayReading.Resolve(publish, utc, 14, Tolerance, now);

        Assert.NotNull(result);
        Assert.Equal(ReadingStatus.Late, result.Status);
        Assert.Equal(3, result.Reading!.Views);
        Assert.Equal(360.5, result.AgeHours);

        ViewReading[] pacific =
        [
            new(new DateTimeOffset(2026, 10, 30, 10, 0, 0, TimeSpan.FromHours(-7)), 1),
            new(new DateTimeOffset(2026, 10, 31, 10, 0, 0, TimeSpan.FromHours(-7)), 2),
            new(new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.FromHours(-8)), 3),
        ];
        var local = DayReading.Resolve(publish.ToOffset(TimeSpan.FromHours(-7)), pacific, 14, Tolerance, now);
        Assert.Equal(result.Status, local!.Status);
        Assert.Equal(result.AgeHours, local.AgeHours);
    }

    [Fact]
    public void DayReading_Resolve_PublishTimeRecomputed_UsesThePublishTimePassed()
    {
        var uploadsTime = P - D(1);
        var reading = new[] { new ViewReading(P + D(15, 12), 9) };

        Assert.Equal(ReadingStatus.Missing, DayReading.Resolve(uploadsTime, reading, 14, Tolerance, P + D(15, 12))!.Status);
        var statsResult = DayReading.Resolve(P, reading, 14, Tolerance, P + D(15, 12));
        Assert.Equal(ReadingStatus.Late, statsResult!.Status);
        Assert.Equal(372, statsResult.AgeHours);

        Assert.Equal(ReadingStatus.Missing, DayReading.Resolve(uploadsTime, [], 14, Tolerance, P + D(15, 12))!.Status);
        Assert.Null(DayReading.Resolve(P, [], 14, Tolerance, P + D(15, 12)));
        Assert.Equal(P + D(16), DayReading.Deadline(P, 14, Tolerance));
        Assert.Equal(P + D(15), DayReading.Deadline(uploadsTime, 14, Tolerance));
    }

    [Fact]
    public void DayReading_Resolve_UnorderedReadings_PicksEarliestQualifying()
    {
        var unordered = Readings(P, D(15), D(14, 3), D(13), D(16));
        var now = P + D(16);

        var a = DayReading.Resolve(P, unordered, 14, Tolerance, now);
        var b = DayReading.Resolve(P, unordered.OrderBy(r => r.CapturedAt).ToArray(), 14, Tolerance, now);
        var c = DayReading.Resolve(P, unordered.OrderByDescending(r => r.CapturedAt).ToArray(), 14, Tolerance, now);

        Assert.Equal(ReadingStatus.OnTime, a!.Status);
        Assert.Equal(P + D(14, 3), a.Reading!.CapturedAt);
        Assert.Equal(a, b);
        Assert.Equal(a, c);
    }

    [Fact]
    public void DayReading_Resolve_SameReadingsBothDays_EachDayPicksItsOwnReading()
    {
        var daily = Enumerable.Range(6, 9).Select(d => D(d, 2)).ToArray();
        var readings = Readings(P, daily);

        var day7 = DayReading.Resolve(P, readings, 7, Tolerance, P + D(14, 2));
        var day14 = DayReading.Resolve(P, readings, 14, Tolerance, P + D(14, 2));

        Assert.Equal(P + D(7, 2), day7!.Reading!.CapturedAt);
        Assert.Equal(ReadingStatus.OnTime, day7.Status);
        Assert.Equal(P + D(14, 2), day14!.Reading!.CapturedAt);
        Assert.Equal(ReadingStatus.OnTime, day14.Status);
    }

    [Fact]
    public void DayReading_Deadline_IsPublishPlusDayPlusTolerance()
    {
        Assert.Equal(P + D(16), DayReading.Deadline(P, 14, 2));
        Assert.Equal(P + D(9), DayReading.Deadline(P, 7, 2));
        Assert.Equal(P + D(8), DayReading.Deadline(P, 7, 1));
    }
}
