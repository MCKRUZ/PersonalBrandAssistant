using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The status report reads settings only through this view, so a field that fails to map would show the owner a
// wrong gate or ceiling. The quota day must be Google's Pacific day, or the report and the guard disagree.
public class FormatPredictorSettingsReaderTests
{
    [Fact]
    public void Read_MapsOptions_AndUsesPacificQuotaDay()
    {
        var options = new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions
        {
            Enabled = true,
            ApprovalReference = "2026-12-01 ticket 123",
            Quota = new FormatPredictorQuotaOptions { SearchDailyCalls = 80 },
            Enrolment = new FormatPredictorEnrolmentOptions { StratumTarget = 40 },
            Labelling = new FormatPredictorLabellingOptions { Enabled = true, LabellerVersion = "v7", MaxCallsPerDay = 900, CheckSize = 50 },
            Results = new FormatPredictorResultsOptions { PoorCoverageShare = 0.7, PaceBands = [2, 4], Draws = 4000 },
        });
        var now = new DateTimeOffset(2026, 7, 1, 6, 30, 0, TimeSpan.Zero);
        var reader = new FormatPredictorSettingsReader(options, new TestClock(now));

        var view = reader.Read();

        // Thresholds hold lists (reference equality in the record), so they are compared on their own below.
        Assert.Equal(
            new FormatPredictorSettingsView(true, false, true, false, FormatPredictorSource.Fixture, new DateOnly(2026, 6, 30),
                4000, 80, 5000, 40, now, new DateTimeOffset(2026, 6, 30, 7, 0, 0, TimeSpan.Zero), view.Tracking,
                new LabellingSettingsView(true, "v7", 900, 50, 29), view.Results, view.LiveWeek,
                new FormatPredictorModelsOptions().ToView()),
            view);
        // Seven days ending today; 2026-06-30 is a summer day, so it runs from 07:00 UTC to 07:00 UTC.
        Assert.Equal(new DateOnly(2026, 6, 24), view.LiveWeek.Days[0].Day);
        Assert.Equal(new QuotaDayWindow(new DateOnly(2026, 6, 30), new DateTimeOffset(2026, 6, 30, 7, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 7, 1, 7, 0, 0, TimeSpan.Zero)), view.LiveWeek.Days[^1]);
        Assert.Equal(7, view.LiveWeek.Days.Count);
        Assert.Equal((10000, 100, 10000), (view.LiveWeek.SharedGoogleLimit, view.LiveWeek.SearchGoogleLimit, view.LiveWeek.BatchGetStatsGoogleLimit));
        AssertSameThresholds(new FormatPredictorTrackingOptions().ToThresholds(), view.Tracking);
        Assert.Equal((0.7, 0.5, 0.10, 0.9, 0.10, 4000, 500), (view.Results.PoorCoverageShare, view.Results.MissingShareLimit,
            view.Results.SpreadTestAlpha, view.Results.BestFormatProbability, view.Results.GoodBetThreshold, view.Results.Draws,
            view.Results.BootstrapRuns));
        Assert.Equal([2.0, 4.0], view.Results.PaceBands);
        Assert.Equal((29, 36), (view.Results.UnapprovedKeptDays, view.Results.ApprovedKeptMonths));

        options.CurrentValue = new FormatPredictorOptions { ApprovalReference = "   " };
        Assert.False(reader.Read().HasApprovalReference);
    }

    // The status backlog uses the same cutoff as the sweep only if the thresholds come from the live options,
    // so a non-default recheck period must reach the view.
    [Fact]
    public void Read_MapsNowQuotaDayStartAndTrackingThresholds()
    {
        var tracking = new FormatPredictorTrackingOptions { ExistenceRecheckDays = 10, ReadingDay = 21 };
        var options = new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions { Tracking = tracking });
        var now = new DateTimeOffset(2026, 1, 16, 7, 59, 0, TimeSpan.Zero);

        var view = new FormatPredictorSettingsReader(options, new TestClock(now)).Read();

        Assert.Equal(now, view.Now);
        Assert.Equal(new DateOnly(2026, 1, 15), view.CurrentQuotaDay);
        Assert.Equal(new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero), view.QuotaDayStartedAt);
        AssertSameThresholds(tracking.ToThresholds(), view.Tracking);
        Assert.Equal((10, 21), (view.Tracking.ExistenceRecheckDays, view.Tracking.ReadingDay));
    }

    private static void AssertSameThresholds(TrackingThresholds expected, TrackingThresholds actual)
    {
        Assert.Equal(expected.ViewCountEpochs, actual.ViewCountEpochs);
        Assert.Equal(expected.Levels, actual.Levels);
        Assert.Equal(expected, actual with { ViewCountEpochs = expected.ViewCountEpochs, Levels = expected.Levels });
    }

    // Daylight saving ends on Sunday 2026-11-01, so that quota day lasts 25 hours, as Google's quota day does.
    [Fact]
    public void Read_RecentQuotaDays_FollowPacificDaylightSaving()
    {
        var now = new DateTimeOffset(2026, 11, 3, 20, 0, 0, TimeSpan.Zero);
        var reader = new FormatPredictorSettingsReader(
            new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions()), new TestClock(now));

        var days = reader.Read().LiveWeek.Days;

        var fallBack = Assert.Single(days, d => d.Day == new DateOnly(2026, 11, 1));
        Assert.Equal((new DateTimeOffset(2026, 11, 1, 7, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero)),
            (fallBack.Start, fallBack.End));
        Assert.All(days.Zip(days.Skip(1)), pair => Assert.Equal(pair.First.End, pair.Second.Start));
        Assert.Equal(new DateOnly(2026, 11, 3), days[^1].Day);
    }
}
