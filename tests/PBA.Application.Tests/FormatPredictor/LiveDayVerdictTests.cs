using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Enums;
using Xunit;
using H = PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

// Q26 points 2 to 6, each failed on its own from a day that otherwise passes. The measured week needs seven passing
// days in a row, so a point that never fails, or fails a good day, would decide the go or no-go wrongly.
public class LiveDayVerdictTests
{
    private static readonly DateOnly Today = H.Today;

    private static async Task<LiveDayDto> TodayAsync(LiveWeekWorld w) =>
        Assert.Single((await w.ReadAsync()).Days, d => d.QuotaDay == Today);

    [Fact]
    public async Task GoodDay_Passes()
    {
        using var w = new LiveWeekWorld();
        w.GoodDay(Today);

        var day = await TodayAsync(w);

        Assert.True(day.Passes);
        Assert.Empty(day.FailingPoints);
    }

    [Fact]
    public async Task EmptyDay_FailsPoints3To6()
    {
        using var w = new LiveWeekWorld();

        var day = await TodayAsync(w);

        Assert.False(day.Passes);
        Assert.Equal(["3", "4", "4", "5", "6", "6"], day.FailingPoints.Select(p => p[..1]));
    }

    [Fact]
    public async Task QuotaExceeded_FailsPoint2()
    {
        using var w = new LiveWeekWorld();
        w.GoodDay(Today);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.Channels, QuotaCallOutcome.QuotaExceeded);

        Assert.Equal(["2: Google answered quotaExceeded"], (await TodayAsync(w)).FailingPoints);
    }

    [Fact]
    public async Task RetentionRefusedEveryTry_FailsPoint3_NamingTheRefusals()
    {
        using var w = new LiveWeekWorld();
        w.Refusal(Today, 3);

        var day = await TodayAsync(w);

        Assert.Equal((3, 0), (day.RetentionRefusals, day.Attempts));
        Assert.Contains("3: no attempt ran; retention refused 3 times", day.FailingPoints);
    }

    public static TheoryData<string, string, int, int, string?> StepEndings() => new()
    {
        // Point 4: the deadline steps must finish everything due.
        { CollectorStepNames.Tracking, PublicChannelErrorCodes.RateLimited, 40, 10, "4: Tracking ended RateLimited" },
        { CollectorStepNames.Tracking, CollectorStepEndings.Error, 40, 0, "4: Tracking ended Error" },
        { CollectorStepNames.Tracking, CollectorStepEndings.Finished, 40, 39, "4: Tracking answered 39 of 40 due" },
        { CollectorStepNames.ExistenceSweep, PublicChannelErrorCodes.QuotaRefused, 5, 2, "4: ExistenceSweep ended QuotaRefused" },
        // Point 5: discovery's ending doesn't fail the day; a day with no search does, unless every format is full.
        { CollectorStepNames.Discovery, PublicChannelErrorCodes.QuotaRefused, 3, 0, null },
        // Point 6: enrolment fails only on a refused or broken source; labelling's own stops never fail.
        { CollectorStepNames.Enrolment, PublicChannelErrorCodes.NotApproved, 9, 0, "6: Enrolment ended NotApproved" },
        { CollectorStepNames.Enrolment, PublicChannelErrorCodes.Misconfigured, 9, 0, "6: Enrolment ended Misconfigured" },
        { CollectorStepNames.Enrolment, PublicChannelErrorCodes.Transient, 9, 3, null },
        { CollectorStepNames.Labelling, "PromptDrift", 10, 0, null },
        { CollectorStepNames.Labelling, CollectorStepEndings.Error, 10, 0, null },
    };

    // A later attempt that reruns one step decides that step's ending, so these plant the override as attempt 2.
    [Theory]
    [MemberData(nameof(StepEndings))]
    public async Task StepEnding_FailsOnlyTheRightPoint(string step, string ending, int due, int done, string? expected)
    {
        using var w = new LiveWeekWorld();
        w.GoodDay(Today);
        w.Pass(Today, 2, null, DataSource.Fixture, (step, ending, due, done));

        var day = await TodayAsync(w);

        Assert.Equal(expected is null ? [] : [expected], day.FailingPoints);
    }

    [Fact]
    public async Task NoSearch_FailsPoint5_UnlessEveryFormatIsFull()
    {
        using var w = new LiveWeekWorld();
        w.Pass(Today, 1, null, DataSource.Fixture,
            (CollectorStepNames.Discovery, CollectorStepEndings.Finished, 2, 0),
            (CollectorStepNames.Tracking, CollectorStepEndings.Finished, 1, 1),
            (CollectorStepNames.ExistenceSweep, CollectorStepEndings.Finished, 0, 0),
            (CollectorStepNames.Enrolment, CollectorStepEndings.Finished, 0, 0),
            (CollectorStepNames.Labelling, CollectorStepEndings.Finished, 0, 0));
        w.Ledger(Today, QuotaBucket.Search, QuotaLedgerMethods.Search, QuotaCallOutcome.Failed);
        Assert.Equal(["5: no search answered, with 2 formats below target"], (await TodayAsync(w)).FailingPoints);

        w.Pass(Today, 2, null, DataSource.Fixture, (CollectorStepNames.Discovery, CollectorStepEndings.Finished, 0, 0));
        Assert.Empty((await TodayAsync(w)).FailingPoints);
    }

    // Owner steps share the pass but serve the owner's channels, not the study, so the go or no-go for the measured
    // week must not move when one of them stops early. They still show in the day's step list.
    [Fact]
    public async Task OwnerStepsFailing_DontChangeTheStudyVerdict()
    {
        using var w = new LiveWeekWorld();
        w.GoodDay(Today);
        w.Pass(Today, 2, null, DataSource.Fixture,
            (CollectorStepNames.OwnerTracking, PublicChannelErrorCodes.QuotaRefused, 4, 1),
            (CollectorStepNames.OwnerExistenceSweep, PublicChannelErrorCodes.Misconfigured, 2, 0),
            (CollectorStepNames.OwnerScoring, PublicChannelErrorCodes.NotApproved, 1, 0));

        var day = await TodayAsync(w);

        Assert.True(day.Passes);
        Assert.Empty(day.FailingPoints);
        Assert.Equal(PublicChannelErrorCodes.QuotaRefused, Assert.Single(day.Steps, s => s.Step == CollectorStepNames.OwnerTracking).LastEnding);
    }

    // Google's quota is one pool for the whole project, so an owner call answered quotaExceeded still fails point 2.
    [Fact]
    public async Task OwnerCallAnsweredQuotaExceeded_StillFailsPoint2()
    {
        using var w = new LiveWeekWorld();
        w.GoodDay(Today);
        w.Ledger(Today, QuotaBucket.Shared, QuotaLedgerMethods.VideoStats, QuotaCallOutcome.QuotaExceeded, CollectorStepNames.OwnerTracking);

        Assert.Equal(["2: Google answered quotaExceeded"], (await TodayAsync(w)).FailingPoints);
    }

    [Fact]
    public async Task OtherSourcesPassRecord_IsNotCounted()
    {
        using var w = new LiveWeekWorld();
        w.GoodDay(Today);
        w.Pass(Today, 2, null, DataSource.YouTubeApi, (CollectorStepNames.Tracking, PublicChannelErrorCodes.Misconfigured, 1, 0));

        Assert.True((await TodayAsync(w)).Passes);
    }
}
