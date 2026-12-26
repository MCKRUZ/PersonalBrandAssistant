using System.Reflection;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Infrastructure.Configuration;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// ToThresholds is the only place tracking options become the Application mirror. A missing or transposed
// field would silently change every result, so each field is pinned by name with distinct values.
public class TrackingThresholdsMappingTests
{
    private static PropertyInfo[] PublicInstance(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance);

    [Fact]
    public void ToThresholds_EveryScalarCopiedByName()
    {
        var options = new FormatPredictorTrackingOptions
        {
            ObservationDays = 61, UploadsGraceDays = 1, EarlyReadingDay = 6, ReadingDay = 15, LateToleranceDays = 4,
            LikelyShortMaxSeconds = 179, VanishAfterMisses = 3, MinHoursBetweenMisses = 21, ExistenceRecheckDays = 24,
        };

        var thresholds = options.ToThresholds();

        var scalars = PublicInstance(typeof(TrackingThresholds)).Where(p => p.PropertyType == typeof(int)).ToList();
        Assert.Equal(9, scalars.Count);
        foreach (var property in scalars)
        {
            var expected = typeof(FormatPredictorTrackingOptions).GetProperty(property.Name)!.GetValue(options);
            Assert.True(Equals(expected, property.GetValue(thresholds)), property.Name);
        }
    }

    [Fact]
    public void ToThresholds_PropertyNamesMatchOptions()
    {
        var mirror = PublicInstance(typeof(TrackingThresholds)).Select(p => p.Name).Where(n => n != "EqualityContract");
        var options = PublicInstance(typeof(FormatPredictorTrackingOptions)).Select(p => p.Name);

        Assert.Equal(options.Order(), mirror.Order());
    }

    [Fact]
    public void ToThresholds_EpochsCopiedAsDates()
    {
        var options = new FormatPredictorTrackingOptions { ViewCountEpochs = [new DateOnly(2026, 8, 27)] };

        Assert.Equal([new DateOnly(2026, 8, 27)], options.ToThresholds().ViewCountEpochs);
    }

    [Fact]
    public void ToThresholds_NullLists_UseDefaults()
    {
        var thresholds = new FormatPredictorTrackingOptions().ToThresholds();

        Assert.Equal(FormatPredictorTrackingOptions.DefaultViewCountEpochs, thresholds.ViewCountEpochs);
        Assert.Equal([1_000L, 10_000L, 100_000L], thresholds.Levels);
    }

    [Fact]
    public void ToThresholds_ListsAreCopies()
    {
        var levels = new List<long> { 1_000, 10_000, 100_000 };
        var thresholds = new FormatPredictorTrackingOptions { Levels = levels }.ToThresholds();

        levels[0] = 7;

        Assert.Equal(1_000, thresholds.Levels[0]);
    }
}
