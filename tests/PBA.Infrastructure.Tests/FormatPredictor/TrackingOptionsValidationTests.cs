using Microsoft.Extensions.Options;
using PBA.Infrastructure.Configuration;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Tracking settings that would delete history on one false omission, let stored rows outlive the
// existence re-check, or make a reading window meaningless must stop the app. Each failing case changes
// one value from valid defaults and sits beside its passing boundary.
public class TrackingOptionsValidationTests
{
    private static ValidateOptionsResult Validate(FormatPredictorOptions options) =>
        new FormatPredictorOptionsValidator(new TestHostEnvironment("Development"), TimeZoneInfo.FindSystemTimeZoneById, () => null)
            .Validate(Options.DefaultName, options);

    private static FormatPredictorOptions WithTracking(FormatPredictorTrackingOptions tracking) =>
        new() { Tracking = tracking };

    private static void AssertFailsNaming(FormatPredictorOptions options, params string[] names)
    {
        var result = Validate(options);
        Assert.True(result.Failed);
        foreach (var name in names)
        {
            Assert.Contains(name, result.FailureMessage);
        }
    }

    [Fact]
    public void TrackingDefaults_MatchPlanTable()
    {
        var t = new FormatPredictorTrackingOptions();

        Assert.Equal(60, t.ObservationDays);
        Assert.Equal(2, t.UploadsGraceDays);
        Assert.Equal(7, t.EarlyReadingDay);
        Assert.Equal(14, t.ReadingDay);
        Assert.Equal(2, t.LateToleranceDays);
        Assert.Equal(180, t.LikelyShortMaxSeconds);
        Assert.Equal(2, t.VanishAfterMisses);
        Assert.Equal(20, t.MinHoursBetweenMisses);
        Assert.Equal(25, t.ExistenceRecheckDays);
        Assert.Null(t.ViewCountEpochs);
        Assert.Null(t.Levels);
        Assert.Equal(
            [new DateOnly(2025, 3, 31), new DateOnly(2026, 8, 27), new DateOnly(2026, 11, 16)],
            t.ViewCountEpochsOrDefault());
        Assert.Equal([1_000L, 10_000L, 100_000L], t.LevelsOrDefault());
        Assert.Equal(600, new FormatPredictorQuotaOptions().BatchGetStatsPerMinute);
    }

    [Fact]
    public void Validate_DefaultsWithTracking_Succeed() =>
        Assert.True(Validate(WithTracking(new FormatPredictorTrackingOptions())).Succeeded);

    [Theory]
    [InlineData(nameof(FormatPredictorTrackingOptions.ObservationDays))]
    [InlineData(nameof(FormatPredictorTrackingOptions.EarlyReadingDay))]
    [InlineData(nameof(FormatPredictorTrackingOptions.ReadingDay))]
    [InlineData(nameof(FormatPredictorTrackingOptions.LateToleranceDays))]
    [InlineData(nameof(FormatPredictorTrackingOptions.LikelyShortMaxSeconds))]
    [InlineData(nameof(FormatPredictorTrackingOptions.ExistenceRecheckDays))]
    public void Validate_DayCountBelowOne_Fails(string setting)
    {
        var tracking = setting switch
        {
            nameof(FormatPredictorTrackingOptions.ObservationDays) => new FormatPredictorTrackingOptions { ObservationDays = 0 },
            nameof(FormatPredictorTrackingOptions.EarlyReadingDay) => new FormatPredictorTrackingOptions { EarlyReadingDay = 0 },
            nameof(FormatPredictorTrackingOptions.ReadingDay) => new FormatPredictorTrackingOptions { ReadingDay = 0 },
            nameof(FormatPredictorTrackingOptions.LateToleranceDays) => new FormatPredictorTrackingOptions { LateToleranceDays = 0 },
            nameof(FormatPredictorTrackingOptions.LikelyShortMaxSeconds) => new FormatPredictorTrackingOptions { LikelyShortMaxSeconds = 0 },
            _ => new FormatPredictorTrackingOptions { ExistenceRecheckDays = 0 },
        };

        AssertFailsNaming(WithTracking(tracking), $"FormatPredictor:Tracking:{setting}");
    }

    [Fact]
    public void Validate_UploadsGraceDays_ZeroAllowedNegativeFails()
    {
        Assert.True(Validate(WithTracking(new FormatPredictorTrackingOptions { UploadsGraceDays = 0 })).Succeeded);
        AssertFailsNaming(WithTracking(new FormatPredictorTrackingOptions { UploadsGraceDays = -1 }),
            "FormatPredictor:Tracking:UploadsGraceDays");
    }

    [Fact]
    public void Validate_EarlyWindowReachesReadingDay_Fails()
    {
        AssertFailsNaming(
            WithTracking(new FormatPredictorTrackingOptions { EarlyReadingDay = 7, LateToleranceDays = 7, ReadingDay = 14 }),
            "FormatPredictor:Tracking:ReadingDay");
        Assert.True(Validate(WithTracking(
            new FormatPredictorTrackingOptions { EarlyReadingDay = 7, LateToleranceDays = 6, ReadingDay = 14 })).Succeeded);
        AssertFailsNaming(
            WithTracking(new FormatPredictorTrackingOptions { EarlyReadingDay = 14, ReadingDay = 14 }),
            "FormatPredictor:Tracking:ReadingDay");
    }

    [Fact]
    public void Validate_VanishAfterMissesBelowTwo_Fails()
    {
        AssertFailsNaming(WithTracking(new FormatPredictorTrackingOptions { VanishAfterMisses = 1 }),
            "FormatPredictor:Tracking:VanishAfterMisses");
        Assert.True(Validate(WithTracking(new FormatPredictorTrackingOptions { VanishAfterMisses = 2 })).Succeeded);
    }

    [Fact]
    public void Validate_MinHoursBetweenMissesBelowTwelve_Fails()
    {
        AssertFailsNaming(WithTracking(new FormatPredictorTrackingOptions { MinHoursBetweenMisses = 11 }),
            "FormatPredictor:Tracking:MinHoursBetweenMisses");
        Assert.True(Validate(WithTracking(new FormatPredictorTrackingOptions { MinHoursBetweenMisses = 12 })).Succeeded);
        Assert.True(Validate(WithTracking(new FormatPredictorTrackingOptions { MinHoursBetweenMisses = 200 })).Succeeded);
    }

    [Fact]
    public void Validate_ExistenceRecheckNotBelowConfirmationMinusMargin_Fails()
    {
        AssertFailsNaming(WithTracking(new FormatPredictorTrackingOptions { ExistenceRecheckDays = 29 }),
            "FormatPredictor:Tracking:ExistenceRecheckDays", "ConfirmationDays");
        Assert.True(Validate(WithTracking(new FormatPredictorTrackingOptions { ExistenceRecheckDays = 28 })).Succeeded);

        var wideMargin = new FormatPredictorRetentionOptions { SafetyMarginDays = 3 };
        AssertFailsNaming(
            new FormatPredictorOptions { Retention = wideMargin, Tracking = new() { ExistenceRecheckDays = 27 } },
            "FormatPredictor:Tracking:ExistenceRecheckDays");
        Assert.True(Validate(
            new FormatPredictorOptions { Retention = wideMargin, Tracking = new() { ExistenceRecheckDays = 26 } }).Succeeded);
    }

    [Theory]
    [InlineData(nameof(FormatPredictorRetentionOptions.MetadataDays))]
    [InlineData(nameof(FormatPredictorRetentionOptions.TextDays))]
    public void Validate_ExistenceRecheckNotBelowMetadataOrTextClock_Fails(string clock)
    {
        var retention = clock == nameof(FormatPredictorRetentionOptions.MetadataDays)
            ? new FormatPredictorRetentionOptions { MetadataDays = 20 }
            : new FormatPredictorRetentionOptions { TextDays = 20 };

        AssertFailsNaming(
            new FormatPredictorOptions { Retention = retention, Tracking = new() { ExistenceRecheckDays = 25 } },
            "FormatPredictor:Tracking:ExistenceRecheckDays", $"Retention:{clock}");
        Assert.True(Validate(
            new FormatPredictorOptions { Retention = retention, Tracking = new() { ExistenceRecheckDays = 18 } }).Succeeded);
    }

    public static TheoryData<string, DateOnly[], bool> EpochCases => new()
    {
        { "descending", [new(2026, 8, 27), new(2025, 3, 31)], false },
        { "duplicate", [new(2025, 3, 31), new(2025, 3, 31)], false },
        { "defaults plus one", [new(2025, 3, 31), new(2026, 8, 27), new(2026, 11, 16), new(2027, 5, 1)], true },
        { "empty", [], true },
    };

    [Theory]
    [MemberData(nameof(EpochCases))]
    public void Validate_EpochsNotStrictlyAscending_Fails(string name, DateOnly[] epochs, bool valid)
    {
        var options = WithTracking(new FormatPredictorTrackingOptions { ViewCountEpochs = epochs });

        if (valid)
            Assert.True(Validate(options).Succeeded, name);
        else
            AssertFailsNaming(options, "FormatPredictor:Tracking:ViewCountEpochs");
    }

    [Theory]
    [InlineData(new long[] { 1_000, 10_000 })]
    [InlineData(new long[] { 1_000, 10_000, 100_000, 1_000_000 })]
    [InlineData(new long[] { 10_000, 1_000, 100_000 })]
    [InlineData(new long[] { 1_000, 1_000, 100_000 })]
    [InlineData(new long[] { 0, 10, 100 })]
    public void Validate_LevelsShape_Fails(long[] levels) =>
        AssertFailsNaming(WithTracking(new FormatPredictorTrackingOptions { Levels = levels }),
            "FormatPredictor:Tracking:Levels");

    [Fact]
    public void Validate_LevelsAscendingThree_Succeeds() =>
        Assert.True(Validate(WithTracking(new FormatPredictorTrackingOptions { Levels = [500, 5_000, 50_000] })).Succeeded);

    [Theory]
    [InlineData(0, false)]
    [InlineData(601, false)]
    [InlineData(1, true)]
    [InlineData(600, true)]
    public void Validate_BatchGetStatsPerMinuteOutOfRange_Fails(int perMinute, bool valid)
    {
        var options = new FormatPredictorOptions { Quota = new() { BatchGetStatsPerMinute = perMinute } };

        if (valid)
            Assert.True(Validate(options).Succeeded);
        else
            AssertFailsNaming(options, "FormatPredictor:Quota:BatchGetStatsPerMinute");
    }

    [Fact]
    public void Validate_SeveralTrackingErrors_AllReported() =>
        AssertFailsNaming(WithTracking(new FormatPredictorTrackingOptions { ReadingDay = 0, VanishAfterMisses = 1 }),
            "FormatPredictor:Tracking:ReadingDay", "FormatPredictor:Tracking:VanishAfterMisses");
}
