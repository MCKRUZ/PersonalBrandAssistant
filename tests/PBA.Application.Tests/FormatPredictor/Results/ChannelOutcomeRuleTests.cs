using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Results;

// Each enrolled channel's result decides every rate on the page, so every rule must hold exactly as the
// plan states, in its order, and no channel may land in two outcomes or none.
public class ChannelOutcomeRuleTests
{
    private const long Level = 10_000;
    private static readonly DateTimeOffset Enrolled = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Enrolled.AddDays(100);
    private static readonly OutcomeSettings Settings = new(Level, 60, 2, 14, 2,
        [new DateOnly(2026, 8, 27), new DateOnly(2026, 11, 16)], 0.8, 0.5);

    private static WindowVideoFacts Video(ReadingStatus status = ReadingStatus.OnTime, bool reached = true,
        bool? likelyShort = false, DateTimeOffset? vanishedAt = null, DateTimeOffset? absentSince = null,
        long[]? levels = null) => new(
        new DayFourteenRow(status, Enrolled.AddDays(20), levels ?? [1_000, 10_000, 100_000],
            status == ReadingStatus.Missing ? [null, null, null] : [true, reached, false], likelyShort),
        vanishedAt, absentSince);

    private static ChannelResultFacts Channel(params WindowVideoFacts[] videos) =>
        new(Enrolled, CohortStatus.Enrolled, Enrolled.AddDays(62), 5, 62, videos);

    private static ChannelResult Evaluate(ChannelResultFacts facts, DateTimeOffset? now = null, OutcomeSettings? settings = null) =>
        ChannelOutcomeRule.Evaluate(facts, settings ?? Settings, now ?? Later);

    [Fact]
    public void Evaluate_HalfReached_Success_UnderHalf_Failure()
    {
        Assert.Equal(ChannelOutcome.Success, Evaluate(Channel(Video(), Video(reached: false))).Outcome);
        Assert.Equal(ChannelOutcome.Failure, Evaluate(Channel(Video(), Video(reached: false), Video(reached: false))).Outcome);
    }

    [Fact]
    public void Evaluate_ResultNotYetDue_StillRunning()
    {
        Assert.Equal(ChannelOutcome.StillRunning, Evaluate(Channel(Video()), Enrolled.AddDays(78).AddTicks(-1)).Outcome);
        Assert.Equal(ChannelOutcome.Success, Evaluate(Channel(Video()), Enrolled.AddDays(78)).Outcome);
    }

    [Fact]
    public void Evaluate_DueButWindowOpenOrRowAbsent_Overdue()
    {
        Assert.Equal(ChannelOutcome.Overdue, Evaluate(Channel(Video()) with { WindowClosedAt = null }).Outcome);
        Assert.Equal(ChannelOutcome.Overdue, Evaluate(Channel(Video(), new WindowVideoFacts(null, null, null))).Outcome);
    }

    [Fact]
    public void Evaluate_ChecksUnderEightyPercent_PoorlyWatched()
    {
        Assert.Equal(ChannelOutcome.PoorlyWatched, Evaluate(Channel(Video()) with { UploadsChecksSucceeded = 49 }).Outcome);
        Assert.Equal(ChannelOutcome.Success, Evaluate(Channel(Video()) with { UploadsChecksSucceeded = 50 }).Outcome);
    }

    // The database shape of a channel tracking never started: no coverage row, so no closed window and no checks.
    // Its result is due but was never produced, so it stays on the page as overdue rather than being left out.
    [Fact]
    public void Evaluate_NoTrackingRow_Overdue()
    {
        var untracked = Channel() with { WindowClosedAt = null, UploadsChecksSucceeded = 0 };

        Assert.Equal(ChannelOutcome.Overdue, Evaluate(untracked).Outcome);
    }

    [Fact]
    public void Evaluate_UploadsAtEnrolmentUnknown_QuitterByWindowVideosAlone_AndFlagged()
    {
        var unknown = Channel(Video(), Video(), Video()) with { UploadsSeenAtEnrolment = null };

        Assert.Equal((false, true), (Evaluate(unknown).IsQuitter, Evaluate(unknown).UploadsAtEnrolmentUnknown));
        Assert.True(Evaluate(unknown with { Videos = [Video()] }).IsQuitter);
        Assert.False(Evaluate(Channel(Video())).UploadsAtEnrolmentUnknown);
    }

    // A channel that vanished during its window is judged on what we saw, never left out as poorly watched:
    // with no window videos it fails, and its videos removed before day 14 count as not reaching.
    [Fact]
    public void Evaluate_VanishedDuringWindow_NeverPoorlyWatched_JudgedOnWhatWasSeen()
    {
        var vanished = Channel() with
        {
            Status = CohortStatus.Vanished, WindowClosedAt = Enrolled.AddDays(10), UploadsChecksSucceeded = 2,
        };

        var result = Evaluate(vanished);

        Assert.Equal(ChannelOutcome.Failure, result.Outcome);
        Assert.True(result.VanishedInWindow);
        var removed = Video(ReadingStatus.Missing, vanishedAt: Enrolled.AddDays(9), absentSince: Enrolled.AddDays(8));
        Assert.Equal(ChannelOutcome.Failure, Evaluate(vanished with { Videos = [removed] }).Outcome);
    }

    [Fact]
    public void Evaluate_VanishAfterWindow_ChangesNothing()
    {
        var facts = Channel(Video(), Video(reached: false));

        var after = Evaluate(facts with { Status = CohortStatus.Vanished, WindowClosedAt = Enrolled.AddDays(62) });

        Assert.Equal(Evaluate(facts), after);
        Assert.False(after.VanishedInWindow);
    }

    // The span runs from enrolment to the result (78 days), judged by dates, so a channel that posted nothing
    // is treated exactly like one that posted. This applies to vanished channels too.
    [Fact]
    public void Evaluate_SpanTouchesEpochBoundary_CrossedViewCountChange_ByDatesAlone()
    {
        var early = new OutcomeSettings(Level, 60, 2, 14, 2, [new DateOnly(2026, 12, 20)], 0.8, 0.5);

        Assert.Equal(ChannelOutcome.CrossedViewCountChange, Evaluate(Channel(Video()), settings: early).Outcome);
        Assert.Equal(ChannelOutcome.CrossedViewCountChange, Evaluate(Channel(), settings: early).Outcome);
        var vanished = Channel() with { Status = CohortStatus.Vanished, WindowClosedAt = Enrolled.AddDays(3) };
        Assert.Equal(ChannelOutcome.CrossedViewCountChange, Evaluate(vanished, settings: early).Outcome);
        Assert.Equal(new DateOnly(2026, 11, 16), Evaluate(Channel(Video())).Epoch);
    }

    [Fact]
    public void Evaluate_NoWindowVideos_Failure()
    {
        Assert.Equal(ChannelOutcome.Failure, Evaluate(Channel()).Outcome);
    }

    [Fact]
    public void Evaluate_RemovedBeforeDayFourteen_SettledNotReaching_JudgedByDueAtWithMetadataGone()
    {
        var due = Enrolled.AddDays(20);
        var removedBefore = Video(ReadingStatus.Missing, vanishedAt: due.AddDays(3), absentSince: due);
        var removedAfter = Video(ReadingStatus.Missing, vanishedAt: due.AddDays(3), absentSince: due.AddTicks(1));

        var before = Evaluate(Channel(Video(), removedBefore));
        var after = Evaluate(Channel(Video(), removedAfter));

        Assert.Equal((ChannelOutcome.Success, 0), (before.Outcome, before.MissingVideos));
        Assert.Equal((ChannelOutcome.Success, 1), (after.Outcome, after.MissingVideos));
        Assert.Equal(ChannelOutcome.Failure, Evaluate(Channel(Video(reached: false), removedBefore)).Outcome);
    }

    [Fact]
    public void Evaluate_MissingOverHalf_Missing_ExactlyHalf_JudgedOnTheRest()
    {
        var missing = Video(ReadingStatus.Missing);

        Assert.Equal(ChannelOutcome.Missing, Evaluate(Channel(Video(), missing, missing)).Outcome);
        Assert.Equal(ChannelOutcome.Success, Evaluate(Channel(Video(), missing)).Outcome);
        Assert.Equal(ChannelOutcome.Missing, Evaluate(Channel(missing)).Outcome);
    }

    [Fact]
    public void Evaluate_OnTimeOnly_LateCountsAsMissing()
    {
        var late = Video(ReadingStatus.Late);

        Assert.Equal(ChannelOutcome.Success, Evaluate(Channel(late)).Outcome);
        Assert.Equal(ChannelOutcome.Missing, Evaluate(Channel(late), settings: Settings with { OnTimeOnly = true }).Outcome);
    }

    [Fact]
    public void Evaluate_RowWithoutAskedLevel_CountsAsMissingAndIsCounted()
    {
        var other = Video(levels: [1_000, 20_000, 100_000]);

        var result = Evaluate(Channel(Video(), other));

        Assert.Equal((1, 1, ChannelOutcome.Success), (result.MissingVideos, result.LevelNotStored, result.Outcome));
    }

    // Q8: a quitter has fewer than 3 uploads by the end of its window, counting those seen at enrolment.
    // It is judged by its videos like any other channel (Q24).
    [Fact]
    public void Evaluate_QuitterFlag_CountsUploadsAtEnrolmentPlusWindowVideos()
    {
        var two = Channel(Video(), Video()) with { UploadsSeenAtEnrolment = 0 };

        Assert.Equal((ChannelOutcome.Success, true), (Evaluate(two).Outcome, Evaluate(two).IsQuitter));
        Assert.False(Evaluate(two with { UploadsSeenAtEnrolment = 1 }).IsQuitter);
        Assert.True(Evaluate(Channel() with { UploadsSeenAtEnrolment = 2 }).IsQuitter);
    }

    [Fact]
    public void Evaluate_Length_ByMoreThanHalfOfSettledVideos()
    {
        Assert.Equal(ChannelLength.Shorts, Evaluate(Channel(Video(likelyShort: true), Video(likelyShort: true), Video())).Length);
        Assert.Equal(ChannelLength.Long, Evaluate(Channel(Video(), Video())).Length);
        Assert.Equal(ChannelLength.Mixed, Evaluate(Channel(Video(likelyShort: true), Video())).Length);
        Assert.Equal(ChannelLength.Unknown, Evaluate(Channel(Video(likelyShort: null), Video(likelyShort: null), Video())).Length);
        Assert.Equal(ChannelLength.PostedNothing, Evaluate(Channel()).Length);
    }

    // Rule order: each channel below meets two rules and must land in the earlier one.
    [Fact]
    public void Evaluate_RulesApplyInOrder()
    {
        var early = new OutcomeSettings(Level, 60, 2, 14, 2, [new DateOnly(2026, 12, 20)], 0.8, 0.5);
        var poorAndCrossed = Channel(Video()) with { UploadsChecksSucceeded = 0 };
        var crossedNoVideos = Channel();
        var overdueAndPoor = Channel(Video()) with { WindowClosedAt = null, UploadsChecksSucceeded = 0 };

        Assert.Equal(ChannelOutcome.PoorlyWatched, Evaluate(poorAndCrossed, settings: early).Outcome);
        Assert.Equal(ChannelOutcome.CrossedViewCountChange, Evaluate(crossedNoVideos, settings: early).Outcome);
        Assert.Equal(ChannelOutcome.Overdue, Evaluate(overdueAndPoor).Outcome);
        Assert.Equal(ChannelOutcome.StillRunning, Evaluate(overdueAndPoor, Enrolled.AddDays(1)).Outcome);
    }

    [Fact]
    public void Evaluate_EveryOutcomeReachable()
    {
        var missing = Video(ReadingStatus.Missing);
        var early = new OutcomeSettings(Level, 60, 2, 14, 2, [new DateOnly(2026, 12, 20)], 0.8, 0.5);
        ChannelOutcome[] seen =
        [
            Evaluate(Channel(Video())).Outcome, Evaluate(Channel(Video(reached: false))).Outcome,
            Evaluate(Channel(missing)).Outcome, Evaluate(Channel(Video()) with { UploadsChecksSucceeded = 0 }).Outcome,
            Evaluate(Channel(Video()), settings: early).Outcome, Evaluate(Channel(Video()) with { WindowClosedAt = null }).Outcome,
            Evaluate(Channel(Video()), Enrolled).Outcome,
        ];

        Assert.Equal(Enum.GetValues<ChannelOutcome>().Order(), seen.Order());
    }
}
