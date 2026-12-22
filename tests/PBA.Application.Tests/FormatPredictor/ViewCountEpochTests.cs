using PBA.Application.Features.FormatPredictor.Tracking;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// YouTube changed how views are counted on three dates. Results must never be compared across a change, so
// each result records the epoch its video was published in and whether its window touched a change day.
public class ViewCountEpochTests
{
    private static readonly DateOnly[] Epochs = [new(2025, 3, 31), new(2026, 8, 27), new(2026, 11, 16)];

    private static DateTimeOffset Utc(int y, int m, int d, int h = 0, int min = 0, int s = 0) =>
        new(y, m, d, h, min, s, TimeSpan.Zero);

    public static TheoryData<string, DateTimeOffset, int, DateOnly?, bool> Cases => new()
    {
        { "before first, clear", Utc(2025, 1, 10, 12), 14, null, false },
        { "window spans a boundary", Utc(2025, 3, 20, 12), 14, null, true },
        { "window ends at D 00:00", Utc(2025, 3, 17), 14, null, true },
        { "window ends tick before D", Utc(2025, 3, 17).AddTicks(-1), 14, null, false },
        { "published at D 00:00", Utc(2025, 3, 31), 14, new DateOnly(2025, 3, 31), true },
        { "published late on D", Utc(2025, 3, 31, 23, 59, 59), 14, new DateOnly(2025, 3, 31), true },
        { "published day after D", Utc(2025, 4, 1), 14, new DateOnly(2025, 3, 31), false },
        { "between boundaries, clear", Utc(2026, 11, 1), 7, new DateOnly(2026, 8, 27), false },
        { "day 7 clear", Utc(2026, 11, 5, 12), 7, new DateOnly(2026, 8, 27), false },
        { "day 14 crosses", Utc(2026, 11, 5, 12), 14, new DateOnly(2026, 8, 27), true },
        { "after last boundary", Utc(2027, 1, 4, 15), 14, new DateOnly(2026, 11, 16), false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Classify_Table_EpochAtPublishAndBoundaryDayTouch(
        string name, DateTimeOffset publish, int day, DateOnly? epoch, bool crossed)
    {
        var result = ViewCountEpoch.Classify(publish, day, Epochs);

        Assert.True(epoch == result.EpochStartedOn, name);
        Assert.True(crossed == result.CrossedEpochChange, name);
    }

    [Fact]
    public void Classify_NonUtcOffset_UsesUtcDate()
    {
        var publish = new DateTimeOffset(2025, 3, 30, 17, 0, 0, TimeSpan.FromHours(-8));

        var result = ViewCountEpoch.Classify(publish, 14, Epochs);

        Assert.Equal(new DateOnly(2025, 3, 31), result.EpochStartedOn);
        Assert.True(result.CrossedEpochChange);
    }

    [Fact]
    public void Classify_NoEpochs_NullNeverCrossed() =>
        Assert.Equal(new EpochClassification(null, false), ViewCountEpoch.Classify(Utc(2026, 8, 27), 14, []));
}
