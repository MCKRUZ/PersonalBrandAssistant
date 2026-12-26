using System.Text.Json;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;
using static PBA.Application.Tests.FormatPredictor.Results.ResultsSeed;

namespace PBA.Application.Tests.FormatPredictor.Results;

// The spec: every rate shows its denominator, failed channels included; every figure is labelled as ours; Shorts and
// long are always reported apart. These tests hold the handler to that on data shaped like the pipeline's.
public class GetFormatPredictorResultsHandlerTests
{
    internal static async Task<Result<FormatPredictorResultsDto>> RunAsync(ApplicationDbContext db, FormatPredictorSettingsView s,
        long? level = null, DateOnly? epoch = null)
    {
        await db.SaveChangesAsync();
        var reader = new Mock<IFormatPredictorSettingsReader>();
        reader.Setup(r => r.Read()).Returns(s);
        return await new GetFormatPredictorResults.Handler(db, reader.Object)
            .Handle(new GetFormatPredictorResults.Query(level, epoch), CancellationToken.None);
    }

    internal static async Task<FormatPredictorResultsDto> ValueAsync(ApplicationDbContext db, FormatPredictorSettingsView s,
        long? level = null, DateOnly? epoch = null)
    {
        var result = await RunAsync(db, s, level, epoch);
        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        return result.Value!;
    }

    private static SeedVideo[] Hit(int n) => [.. Enumerable.Repeat(new SeedVideo(true), n)];

    private static SeedVideo[] Miss(int n) => [.. Enumerable.Repeat(new SeedVideo(false), n)];

    // One channel per group of plan section 1 and per outcome of section 3.
    private static void SeedEveryGroup(ApplicationDbContext db, Guid format)
    {
        Enrolled(db, format, Hit(3));
        Enrolled(db, format, Miss(3));
        Enrolled(db, format, Hit(2), uploadsSeen: 0, pace: 0.5);
        Enrolled(db, format, [new SeedVideo(null)]);
        Enrolled(db, format, Hit(3), checks: 10);
        Enrolled(db, format, Hit(3), tracked: false);
        Enrolled(db, format, Hit(3), enrolledAt: Now.AddDays(-10));
        Enrolled(db, format, [], pace: null);
        Enrolled(db, format, [.. Hit(2), new SeedVideo(true, LikelyShort: true), new SeedVideo(true, LikelyShort: true),
            new SeedVideo(true, LikelyShort: true)], uploadsSeen: null, pace: 4);
        Rejected(db, format, EnrolmentRule.Age);
        Rejected(db, format, EnrolmentRule.StratumCapacity);
        Rejected(db, format, EnrolmentRule.SubscribersVisible);
        Rejected(db, format, EnrolmentRule.Subscribers);
        Rejected(db, format, EnrolmentRule.UploadHistoryAffordable);
        NotEnrolled(db, format, CohortStatus.Candidate);
        NotEnrolled(db, format, CohortStatus.Vanished);
    }

    [Fact]
    public async Task Handle_Funnel_PutsEveryFoundChannelInExactlyOneGroup()
    {
        using var db = CreateContext();
        var format = AddFormat(db, "a");
        SeedEveryGroup(db, format.Id);

        var f = (await ValueAsync(db, Settings())).Funnel.Overall;

        Assert.Equal(16, f.Found);
        Assert.Equal((1, 1, 1, 1, 1, 0, 0), (f.OverSubscriberCap, f.SubscribersHidden, f.AgeUndeterminable, f.TooOld, f.FormatFull,
            f.EvaluationFailed, f.Unclassified));
        Assert.Equal((1, 1, 1, 9), (f.FormatFull, f.VanishedBeforeEvaluation, f.WaitingForEvaluation, f.Enrolled));
        Assert.Equal(new OutcomeCountsDto(3, 2, 1, 1, 0, 1, 1), f.Outcomes);
        Assert.Equal(f.Found, f.OverSubscriberCap + f.SubscribersHidden + f.AgeUndeterminable + f.TooOld + f.FormatFull
            + f.EvaluationFailed + f.Unclassified + f.VanishedBeforeEvaluation + f.WaitingForEvaluation + f.Enrolled);
        Assert.Equal(f.Enrolled, f.Outcomes.Success + f.Outcomes.Failure + f.Outcomes.Missing + f.Outcomes.PoorlyWatched
            + f.Outcomes.CrossedViewCountChange + f.Outcomes.Overdue + f.Outcomes.StillRunning);
        Assert.Equal((1, new MissingByVideosDto(1, 0, 0), 1), (f.Quitters, f.MissingByWindowVideos, f.UploadsAtEnrolmentUnknown));
    }

    // Q8: a quitter whose 2 videos both pass is a success, counted in QuitterSuccesses; the optimistic figure drops
    // it; the worst case counts the missing channel as a failure. Every left-out count is listed, zeros included.
    [Fact]
    public async Task Handle_B0_ThreeWaysCarryEveryDenominator()
    {
        using var db = CreateContext();
        var format = AddFormat(db, "a");
        Enrolled(db, format.Id, Hit(3));
        Enrolled(db, format.Id, Hit(3));
        Enrolled(db, format.Id, Hit(2), uploadsSeen: 0);
        Enrolled(db, format.Id, Miss(3));
        Enrolled(db, format.Id, Miss(3));
        Enrolled(db, format.Id, [new SeedVideo(null)]);

        var b0 = (await ValueAsync(db, Settings())).B0;

        Assert.Equal((5, 3, 2, 1, 1, 0.6), (b0.Headline.N, b0.Headline.Successes, b0.Headline.Failures, b0.Headline.Quitters,
            b0.Headline.QuitterSuccesses, b0.Headline.RawShare!.Value));
        Assert.Equal((4, 2, 0), (b0.Optimistic.N, b0.Optimistic.Successes, b0.Optimistic.Quitters));
        Assert.Equal((6, 3, 3), (b0.WorstCase.N, b0.WorstCase.Successes, b0.WorstCase.Failures));
        Assert.Equal([RateCounting.MissingReason, RateCounting.PoorlyWatchedReason, RateCounting.CrossedReason,
            RateCounting.OverdueReason, RateCounting.StillRunningReason], b0.Headline.Exclusions.Select(e => e.Reason));
        Assert.Equal(1, b0.Headline.Exclusions[0].Count);
        Assert.Equal(1, b0.Optimistic.Exclusions.Single(e => e.Reason == RateCounting.QuittersReason).Count);
        Assert.DoesNotContain(b0.WorstCase.Exclusions, e => e.Reason == RateCounting.MissingReason);
        Assert.All(new[] { b0.Headline, b0.Optimistic, b0.WorstCase }, r => Assert.Equal("ours", r.Source));
    }

    // Handoff 2.3: feasibility and work are shown beside the odds, never blended in, so changing them moves nothing.
    [Fact]
    public async Task Handle_Rows_ShowFeasibilityBesideOdds_NeverBlended_EmptyFormatUnpooledLast()
    {
        async Task<FormatPredictorResultsDto> Seeded(int ai)
        {
            using var db = CreateContext();
            var a = AddFormat(db, "a", ai: ai, work: 3);
            var b = AddFormat(db, "b");
            AddFormat(db, "c");
            Channels(db, a.Id, 4, 10);
            Channels(db, b.Id, 2, 10);
            return await ValueAsync(db, Settings());
        }

        var low = await Seeded(1);
        var high = await Seeded(5);

        Assert.Equal((1, 3), (low.Formats.Single(r => r.Key == "a").AiFeasibility, low.Formats.Single(r => r.Key == "a").WorkPerVideo));
        Assert.Equal(low.Formats.Select(r => r.Rates.Headline.Estimate), high.Formats.Select(r => r.Rates.Headline.Estimate));
        var empty = low.Formats[^1];
        Assert.Equal(("c", false, 0, (double?)null), (empty.Key, empty.Rates.Headline.Pooled, empty.Rates.Headline.N, empty.ChanceBest));
        Assert.Equal("No channel in this format has a result yet.", empty.Sentence);
        Assert.StartsWith("Our estimate: between", low.Formats[0].Sentence);
        Assert.All(low.Formats.Take(2), r => Assert.True(r.Rates.Headline.Pooled));
    }

    [Fact]
    public async Task Handle_UnknownLevelOrEpoch_ValidationFailure_StoredLevelAccepted()
    {
        using var db = CreateContext();
        Channels(db, AddFormat(db, "a").Id, 1, 2);
        var s = Settings();

        Assert.Equal(ResultFailureType.Validation, (await RunAsync(db, s, level: 5_000)).FailureType);
        Assert.Equal(ResultFailureType.Validation, (await RunAsync(db, s, epoch: new DateOnly(2026, 1, 1))).FailureType);
        var other = s with { Tracking = new FormatPredictorTrackingOptions { Levels = [1_000, 10_000, 50_000] }.ToThresholds() };
        Assert.True((await RunAsync(db, other, level: 100_000)).IsSuccess);
        Assert.Equal([1_000L, 10_000, 50_000, 100_000], (await ValueAsync(db, other)).Levels);
    }

    // The loader filters every query on the source; fixture and live channels never share a rate.
    [Fact]
    public async Task Handle_CountsOnlyTheActiveSource()
    {
        using var db = CreateContext();
        var format = AddFormat(db, "a");
        Enrolled(db, format.Id, Hit(3));
        Enrolled(db, format.Id, Miss(3), source: DataSource.YouTubeApi);
        Enrolled(db, format.Id, Miss(3), source: DataSource.YouTubeApi);
        Rejected(db, format.Id, EnrolmentRule.Age, DataSource.YouTubeApi);

        var fixture = await ValueAsync(db, Settings());
        var live = await ValueAsync(db, Settings(source: FormatPredictorSource.YouTubeApi));

        Assert.Equal((1, 1, 1, true), (fixture.Funnel.Overall.Found, fixture.B0.Headline.N, fixture.B0.Headline.Successes, fixture.Synthetic));
        Assert.Equal((3, 2, 0, false), (live.Funnel.Overall.Found, live.B0.Headline.N, live.B0.Headline.Successes, live.Synthetic));
        Assert.Equal(1, live.Funnel.Overall.TooOld);
    }

    [Fact]
    public async Task Handle_RetentionNote_SaysWhenNothingCanResolve()
    {
        using var db = CreateContext();
        AddFormat(db, "a");

        var unapproved = await ValueAsync(db, Settings());
        var approved = await ValueAsync(db, Settings(approved: true));

        Assert.Contains("deleted after 29 days", unapproved.RetentionNote);
        Assert.Contains("due 78 days after enrolment", unapproved.RetentionNote);
        Assert.Contains("kept for 36 months", approved.RetentionNote);
        Assert.Equal(ResultsWording.Ours, unapproved.Wording);
        Assert.Equal(3, unapproved.Limits.Count);
    }

    // Handoff 2.4: Shorts and long are always reported apart, and neither view may drop a failure.
    [Fact]
    public async Task Handle_Splits_ShortsAndLongViewsAndPaceKeepEveryChannel()
    {
        using var db = CreateContext();
        var format = AddFormat(db, "a");
        SeedEveryGroup(db, format.Id);
        AddFormat(db, "s", FormatLength.LikelyShort);

        var dto = await ValueAsync(db, Settings());

        foreach (var name in new[] { "Shorts and long videos, by format", "Shorts and long videos, by channel", "Posting pace at enrolment" })
        {
            Assert.Equal(dto.B0.Headline.N, dto.Splits.Single(x => x.Name == name).Rows.Sum(r => r.Rate.N));
        }

        var byChannel = dto.Splits.Single(x => x.Name == "Shorts and long videos, by channel").Rows;
        Assert.Equal(1, byChannel.Single(r => r.Label == "Posted nothing").Rate.Failures);
        Assert.Equal(1, byChannel.Single(r => r.Label == "Mostly Shorts").Rate.N);
        Assert.Equal(3, dto.Splits.Single(x => x.Name == "By level").Rows.Count);
        Assert.All(dto.Splits.SelectMany(x => x.Rows), r => Assert.False(r.Rate.Pooled));
    }

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(1.0, 1)]
    [InlineData(3.0, 1)]
    [InlineData(3.01, 2)]
    public void Band_UnderOne_OneToThree_OverThree(double pace, int band) =>
        Assert.Equal(band, SplitBuilder.Band(pace, [1, 3]));

    // The same data must give the same page: a borderline leader can't be named on one refresh and not the next.
    [Fact]
    public async Task Handle_SameData_SamePage()
    {
        using var db = CreateContext();
        Channels(db, AddFormat(db, "a").Id, 6, 20);
        Channels(db, AddFormat(db, "b").Id, 3, 20);

        var first = JsonSerializer.Serialize(await ValueAsync(db, Settings()));
        var second = JsonSerializer.Serialize(await ValueAsync(db, Settings()));

        Assert.Equal(first, second);
    }
}
