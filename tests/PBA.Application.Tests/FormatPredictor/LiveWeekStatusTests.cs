using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using Xunit;
using H = PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

// The owner judges the live week from this block: whether each day passed points 2 to 6 of Q26, and what the
// collector spent. A wrong figure here means a wrong go or no-go, so each figure is planted and read back.
public class LiveWeekStatusTests
{
    private static readonly DateOnly Today = H.Today;

    private static LiveDayDto DayOf(LiveWeekDto week, DateOnly day) => Assert.Single(week.Days, d => d.QuotaDay == day);

    [Fact]
    public async Task Week_IsTheSevenDaysEndingToday_OldestFirst()
    {
        using var w = new LiveWeekWorld();

        var week = await w.ReadAsync();

        Assert.Equal(Enumerable.Range(0, 7).Select(i => Today.AddDays(i - 6)), week.Days.Select(d => d.QuotaDay));
        Assert.Contains("Cloud Console", week.Point1Note);
    }

    [Fact]
    public async Task Day_UseOutcomesRatesAndSearches_ComeFromThatDaysLedger()
    {
        using var w = new LiveWeekWorld();
        w.GoodDay(Today);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.Channels, units: 1);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.VideoDetails, requested: 50, returned: 45);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.VideoDetails, requested: 50, returned: 50);
        w.Ledger(Today, QuotaBucket.BatchGetStats, QuotaLedgerMethods.VideoStats, requested: 40, returned: 30);
        w.Ledger(Today, QuotaBucket.BatchGetStats, QuotaLedgerMethods.VideoStats, QuotaCallOutcome.Failed, requested: 40);
        w.Ledger(Today, QuotaBucket.BatchGetStats, QuotaLedgerMethods.VideoStats, QuotaCallOutcome.RateLimited, requested: 40);
        w.Ledger(Today, QuotaBucket.Search, QuotaLedgerMethods.Search, QuotaCallOutcome.Failed);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.Channels, QuotaCallOutcome.Reserved);
        w.Ledger(Today.AddDays(-1), QuotaBucket.Shared, QuotaLedgerMethods.Channels, units: 7);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.Channels, units: 99, source: DataSource.YouTubeApi);

        var day = DayOf(await w.ReadAsync(), Today);

        Assert.Equal([(QuotaBucket.Shared, 4, 4000, 10000), (QuotaBucket.Search, 2, 90, 100), (QuotaBucket.BatchGetStats, 3, 5000, 10000)],
            day.Buckets.Select(b => (b.Bucket, b.Used, b.OurBudget, b.GoogleLimit)));
        Assert.Equal(new LiveCallsDto(5, 2, 0, 1, 1), day.Calls);
        Assert.Equal(30.0 / 40, day.BatchGetStatsReturnRate);
        Assert.Equal(95.0 / 100, day.VideosListReturnRate);
        Assert.Equal((1, 12), (day.SearchCalls, day.SearchHits));
        Assert.Equal(1, day.Attempts);
    }

    [Fact]
    public async Task Day_BudgetIsTheOneItsLatestPassRanUnder()
    {
        using var w = new LiveWeekWorld();
        w.Pass(Today.AddDays(-2), 1, new Dictionary<string, string>
        {
            [CollectorSettingsKeys.SharedDailyUnits] = "9999", [CollectorSettingsKeys.SearchDailyCalls] = "99",
        });
        w.Pass(Today.AddDays(-2), 2, new Dictionary<string, string>
        {
            [CollectorSettingsKeys.SharedDailyUnits] = "500", [CollectorSettingsKeys.SearchDailyCalls] = "10",
        });

        var week = await w.ReadAsync();

        Assert.Equal((500, 10, 5000), Budgets(DayOf(week, Today.AddDays(-2))));
        Assert.Equal((4000, 90, 5000), Budgets(DayOf(week, Today)));

        static (int, int, int) Budgets(LiveDayDto d) => (d.Buckets[0].OurBudget, d.Buckets[1].OurBudget, d.Buckets[2].OurBudget);
    }

    // A channel found at 06:59 UTC on July 1 was found on the Pacific day June 30.
    [Fact]
    public async Task Funnel_CountsByPacificDay()
    {
        using var w = new LiveWeekWorld();
        var stratum = Guid.NewGuid();
        var start = LiveWeekWorld.StartOf(Today);
        Plant(w, stratum, start.AddMinutes(-1), null);
        Plant(w, stratum, start, start.AddHours(5));
        Plant(w, stratum, start.AddDays(-10), start.AddMinutes(-1));
        Plant(w, stratum, start.AddDays(-10), null);

        var week = await w.ReadAsync();

        Assert.Equal((1, 1), (DayOf(week, Today).NewChannelsFound, DayOf(week, Today).ChannelsEnrolled));
        Assert.Equal((1, 1), (DayOf(week, Today.AddDays(-1)).NewChannelsFound, DayOf(week, Today.AddDays(-1)).ChannelsEnrolled));
    }

    [Fact]
    public async Task Steps_LastEndingIsFromTheLatestAttemptThatRanThem()
    {
        using var w = new LiveWeekWorld();
        w.GoodDay(Today);
        w.Pass(Today, 2, null, DataSource.Fixture, (CollectorStepNames.Tracking, PublicChannelErrorCodes.RateLimited, 40, 10));
        w.Pass(Today, 3, null, DataSource.Fixture, (CollectorStepNames.Tracking, CollectorStepEndings.Finished, 40, 40));

        var day = DayOf(await w.ReadAsync(), Today);

        var tracking = Assert.Single(day.Steps, s => s.Step == CollectorStepNames.Tracking);
        Assert.Equal((CollectorStepEndings.Finished, 40, 40), (tracking.LastEnding, tracking.Due, tracking.Done));
        Assert.Equal(new Dictionary<string, int> { [CollectorStepEndings.Finished] = 2, [PublicChannelErrorCodes.RateLimited] = 1 },
            tracking.EndingsAcrossAttempts);
        Assert.Equal(3, day.Attempts);
        Assert.True(day.Passes);
        Assert.Equal([CollectorStepNames.Discovery, CollectorStepNames.Tracking, CollectorStepNames.ExistenceSweep,
            CollectorStepNames.Enrolment, CollectorStepNames.Labelling], day.Steps.Select(s => s.Step));
    }

    [Fact]
    public async Task Projection_ScalesTrackingAndWorksOutSweepAndEnrolment()
    {
        using var w = new LiveWeekWorld();
        var stratum = Guid.NewGuid();
        var start = LiveWeekWorld.StartOf(Today);
        for (var i = 0; i < 4; i++)
        {
            var channel = Plant(w, stratum, start.AddDays(-20), i < 2 ? start.AddHours(2) : null);
            w.Save(new CohortChannelTracking { CohortChannelId = channel.Id, StartedAt = start.AddDays(-20), Source = DataSource.Fixture });
            w.Save(new CohortVideo { CohortChannelId = channel.Id, VideoId = $"FIXTURE_V{i}a", Source = DataSource.Fixture });
            w.Save(new CohortVideo { CohortChannelId = channel.Id, VideoId = $"FIXTURE_V{i}b", Source = DataSource.Fixture });
        }

        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.Channels, step: CollectorStepNames.Tracking, units: 6);
        w.Ledger(Today.AddDays(-1), QuotaBucket.Shared, QuotaLedgerMethods.Uploads, step: CollectorStepNames.Tracking, units: 2);
        w.Ledger(Today, QuotaBucket.BatchGetStats, QuotaLedgerMethods.VideoStats, step: CollectorStepNames.Tracking, units: 4);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.Channels, step: CollectorStepNames.Enrolment, units: 10);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.Channels, step: CollectorStepNames.ExistenceSweep, units: 50);

        var p = (await w.ReadAsync()).Projection;

        // Tracking: 8 shared units over 2 days for 4 channels is 1 unit per channel per day, so 2,000 at full scale.
        Assert.Equal((4, 2, 1.0, 2000.0, 1000.0), (p.TrackedChannels, p.DaysMeasured, p.TrackingSharedUnitsPerChannelPerDay,
            p.TrackingSharedUnitsPerDayAtFullScale, p.TrackingBatchGetStatsCallsPerDayAtFullScale));
        // Sweep: 2 videos a channel is 4,000 videos (80 calls each for videos.list and batchGetStats) plus 40
        // channels.list calls, every 25 days.
        Assert.Equal((2.0, (40 + 80) / 25.0, 80 / 25.0), (p.VideosPerTrackedChannel, p.SweepSharedUnitsPerDayEstimate,
            p.SweepBatchGetStatsCallsPerDayEstimate));
        Assert.Equal(5.0, p.EnrolmentSharedUnitsPerEnrolledChannel);
    }

    // The week is expected to start small and grow. Three channels tracked yesterday and four today, at 1 unit a
    // channel a day, is 7 units over 7 channel-days: dividing by today's 4 channels for both days would say 0.875
    // and put the 2,000-channel figure 12.5% low.
    [Fact]
    public async Task Projection_GrowingCohort_DividesByEachDaysTrackedChannels()
    {
        using var w = new LiveWeekWorld();
        var stratum = Guid.NewGuid();
        var today = LiveWeekWorld.StartOf(Today);
        for (var i = 0; i < 4; i++)
        {
            var started = i == 0 ? today.AddDays(-1).AddHours(1) : today.AddHours(1);
            var channel = Plant(w, stratum, started.AddDays(-1), started);
            w.Save(new CohortChannelTracking { CohortChannelId = channel.Id, StartedAt = started, Source = DataSource.Fixture });
        }

        // A window closed before the week counts on no day.
        var closed = Plant(w, stratum, today.AddDays(-40), today.AddDays(-39));
        w.Save(new CohortChannelTracking
        {
            CohortChannelId = closed.Id, StartedAt = today.AddDays(-39), WindowClosedAt = today.AddDays(-9), Source = DataSource.Fixture,
        });

        // A window that closed during yesterday, or exactly as today began, counts yesterday only: days are
        // half-open, so yesterday has 3 channels and today 4.
        foreach (var closedAt in new[] { today.AddDays(-1).AddHours(2), today })
        {
            var closedYesterday = Plant(w, stratum, today.AddDays(-3), today.AddDays(-2));
            w.Save(new CohortChannelTracking
            {
                CohortChannelId = closedYesterday.Id, StartedAt = today.AddDays(-2), WindowClosedAt = closedAt,
                Source = DataSource.Fixture,
            });
        }

        w.Ledger(Today.AddDays(-1), QuotaBucket.Shared, QuotaLedgerMethods.Uploads, step: CollectorStepNames.Tracking, units: 3);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.Uploads, step: CollectorStepNames.Tracking, units: 4);

        var p = (await w.ReadAsync()).Projection;

        Assert.Equal((1.0, 2000.0), (p.TrackingSharedUnitsPerChannelPerDay, p.TrackingSharedUnitsPerDayAtFullScale));
    }

    [Fact]
    public async Task Projection_NothingToMeasure_IsNull()
    {
        using var w = new LiveWeekWorld();

        var p = (await w.ReadAsync()).Projection;

        Assert.Null(p.TrackingSharedUnitsPerDayAtFullScale);
        Assert.Null(p.SweepSharedUnitsPerDayEstimate);
        Assert.Null(p.EnrolmentSharedUnitsPerEnrolledChannel);
    }

    private static int _number;

    private static CohortChannel Plant(LiveWeekWorld w, Guid stratum, DateTimeOffset found, DateTimeOffset? enrolled)
    {
        var channel = new CohortChannel
        {
            ChannelId = "FIXTURE_UCLW" + Interlocked.Increment(ref _number), StratumFormatId = stratum,
            Status = enrolled is null ? CohortStatus.Candidate : CohortStatus.Enrolled, FirstFoundAt = found,
            EnrolledAt = enrolled, Source = DataSource.Fixture,
        };
        w.Save(channel);
        return channel;
    }
}
