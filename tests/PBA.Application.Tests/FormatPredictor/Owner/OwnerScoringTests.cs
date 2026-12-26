using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Application.Tests.FormatPredictor.Results;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor.Owner;

// Slice 8 plan, 4.3 and Q48: each owner channel is judged by the study's own rule with the settings stored in its
// prediction, except the view-count change dates, read live. Every ending is reached and scored as Q48 says, a result
// that can still settle waits, and a score is written once.
public class OwnerScoringTests
{
    private const long Level = 10_000;

    private static CohortChannel Owner(ApplicationDbContext db, Guid format, IReadOnlyList<SeedVideo> videos,
        DateTimeOffset? enrolledAt = null, int checks = 62, bool tracked = true) =>
        ResultsSeed.Enrolled(db, format, videos, enrolledAt, uploadsSeen: 0, pace: 0, checks: checks, tracked: tracked, age: 0,
            source: DataSource.OwnerFixture);

    // Stored with no view-count change dates, so a crossing can only come from the live ones.
    private static OwnerPrediction Predict(CohortChannel channel, Guid format, double probability = 0.3) =>
        OwnerPredictionRow.Build(channel.Id, OwnerPredictionKind.B1, null, format, OwnerPlannedLength.Long, probability, 0.1, 0.5,
            10, 3, 7, new DateOnly(2025, 3, 31), CohortJudge.SettingsFor(Settings(), Level, onTimeOnly: false) with { ViewCountEpochs = [] },
            "{}", DataSource.OwnerFixture);

    private static async Task<Dictionary<string, OwnerPredictionScore?>> ScoreAsync(ApplicationDbContext db,
        Dictionary<string, CohortChannel> channels, Guid format)
    {
        var predictions = channels.ToDictionary(c => c.Key, c => Predict(c.Value, format));
        db.OwnerPredictions.AddRange(predictions.Values);
        await db.SaveChangesAsync();
        await OwnerScoring.RunAsync(db, Settings(), Now, default);
        var scores = await db.OwnerPredictionScores.AsNoTracking().ToListAsync();
        return predictions.ToDictionary(p => p.Key, p => scores.SingleOrDefault(s => s.OwnerPredictionId == p.Value.Id));
    }

    [Fact]
    public async Task Run_EveryEnding_IsReachedAndScoredAsQ48Says()
    {
        using var db = CreateContext();
        var format = ResultsSeed.AddFormat(db, "story").Id;
        var channels = new Dictionary<string, CohortChannel>
        {
            ["success"] = Owner(db, format, [new SeedVideo(true), new SeedVideo(true), new SeedVideo(false)]),
            ["failure"] = Owner(db, format, [new SeedVideo(false), new SeedVideo(false), new SeedVideo(true)]),
            ["never"] = Owner(db, format, []),
            ["quitter"] = Owner(db, format, [new SeedVideo(true)]),
            ["poorly"] = Owner(db, format, [new SeedVideo(true), new SeedVideo(true), new SeedVideo(true)], checks: 5),
            ["missing"] = Owner(db, format, [new SeedVideo(null), new SeedVideo(null), new SeedVideo(true)]),
            ["overdue"] = Owner(db, format, [new SeedVideo(true)], tracked: false),
            ["crossed"] = Owner(db, format, [new SeedVideo(true), new SeedVideo(true)], enrolledAt: new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero)),
        };
        await db.SaveChangesAsync();

        var scores = await ScoreAsync(db, channels, format);

        Assert.Equal(OwnerEnding.Success, scores["success"]!.Ending);
        Assert.Equal(0.49, scores["success"]!.Brier!.Value, 10);
        Assert.Equal(OwnerEnding.Failure, scores["failure"]!.Ending);
        Assert.Equal(0.09, scores["failure"]!.Brier!.Value, 10);
        Assert.Equal(OwnerEnding.NeverStarted, scores["never"]!.Ending);
        Assert.False(scores["never"]!.Reached);
        Assert.Equal((OwnerEnding.Success, true), (scores["quitter"]!.Ending, scores["quitter"]!.StoppedPosting));
        Assert.False(scores["success"]!.StoppedPosting);
        Assert.Equal(OwnerEnding.PoorlyWatched, scores["poorly"]!.Ending);
        Assert.Equal(OwnerEnding.MissingReadings, scores["missing"]!.Ending);
        Assert.Equal(OwnerEnding.MissingReadings, scores["overdue"]!.Ending);
        Assert.Equal(OwnerEnding.CrossedViewCountChange, scores["crossed"]!.Ending);
        Assert.Contains("2025-03-31", scores["crossed"]!.ViewCountEpochsJson, StringComparison.Ordinal);
        Assert.All(new[] { "poorly", "missing", "overdue", "crossed" }, k =>
        {
            Assert.Null(scores[k]!.Brier);
            Assert.Equal(0.09, scores[k]!.WorstCaseBrier, 10);
        });
        Assert.All(scores.Values, s => Assert.Equal(DataSource.OwnerFixture, s!.Source));
    }

    [Fact]
    public async Task Run_ResultThatCanStillSettle_Waits()
    {
        using var db = CreateContext();
        var format = ResultsSeed.AddFormat(db, "story").Id;
        var channels = new Dictionary<string, CohortChannel>
        {
            ["running"] = Owner(db, format, [new SeedVideo(true)], enrolledAt: Now.AddDays(-10)),
            ["insideGrace"] = Owner(db, format, [new SeedVideo(true)], enrolledAt: Now.AddDays(-80), tracked: false),
        };
        await db.SaveChangesAsync();

        var scores = await ScoreAsync(db, channels, format);

        Assert.All(scores.Values, Assert.Null);
    }

    [Fact]
    public async Task Run_Twice_WritesEachScoreOnce()
    {
        using var db = CreateContext();
        var format = ResultsSeed.AddFormat(db, "story").Id;
        await db.SaveChangesAsync();
        await ScoreAsync(db, new() { ["success"] = Owner(db, format, [new SeedVideo(true)]) }, format);

        var second = await OwnerScoring.RunAsync(db, Settings(), Now, default);

        Assert.Equal((ModellingEndings.NothingToDo, 0), (second.Ending, second.Scored));
        Assert.Single(await db.OwnerPredictionScores.ToListAsync());
    }

    // Same rule (plan section 8): an owner channel and a study channel with identical videos get the same outcome.
    [Fact]
    public async Task Run_OwnerAndStudyChannelWithIdenticalVideos_GetTheSameOutcome()
    {
        using var db = CreateContext();
        var format = ResultsSeed.AddFormat(db, "story").Id;
        SeedVideo[] videos = [new SeedVideo(true), new SeedVideo(false), new SeedVideo(null), new SeedVideo(true)];
        var study = ResultsSeed.Enrolled(db, format, videos, uploadsSeen: 0, pace: 0);
        await db.SaveChangesAsync();
        var scores = await ScoreAsync(db, new() { ["owner"] = Owner(db, format, videos) }, format);

        var cohort = await ResultsLoader.LoadAsync(db, DataSource.Fixture, 14, "v1", default);
        var judged = CohortJudge.Judge(cohort.Channels, CohortJudge.SettingsFor(Settings(), Level, false), Now)
            .Single(c => c.Channel.Id == study.Id);

        Assert.Equal(ChannelOutcome.Success, judged.Result!.Outcome);
        Assert.Equal(OwnerEnding.Success, scores["owner"]!.Ending);
        Assert.Equal(judged.Result.IsQuitter, scores["owner"]!.StoppedPosting);
    }

    [Fact]
    public async Task Run_LiveSourceWithoutApproval_ReadsAndWritesNothing()
    {
        using var db = CreateContext();

        var report = await OwnerScoring.RunAsync(db, Settings(source: FormatPredictorSource.YouTubeApi),
            Now, default);

        Assert.Equal(ModellingEndings.NotApproved, report.Ending);
    }

    private sealed class ThrowOnScoreSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<OwnerPredictionScore>().Any(e => e.State == EntityState.Added)
                ? throw new InvalidOperationException("planted owner score save failure")
                : ValueTask.FromResult(result);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // All collector steps share one scoped context and the collector moves on after a step throws. Scores staged by a
    // failed owner save must not ride along on the next step's save (Discovery runs straight after).
    [Fact]
    public async Task Step_SaveThrows_LeavesNothingStagedForTheNextStep()
    {
        var name = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name);
        await using (var seed = new ApplicationDbContext(options.Options))
        {
            var format = ResultsSeed.AddFormat(seed, "story").Id;
            var channel = Owner(seed, format, [new SeedVideo(true), new SeedVideo(true), new SeedVideo(false)]);
            await seed.SaveChangesAsync();
            seed.OwnerPredictions.Add(Predict(channel, format));
            await seed.SaveChangesAsync();
        }

        await using var db = new ApplicationDbContext(options.AddInterceptors(new ThrowOnScoreSave()).Options);
        var settings = new Mock<IFormatPredictorSettingsReader>();
        settings.Setup(r => r.Read()).Returns(Settings());
        var step = new OwnerScoringStep(db, settings.Object, new FixedClock(Now), NullLogger<OwnerScoringStep>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => step.RunAsync(default));

        Assert.Empty(db.ChangeTracker.Entries());
    }
}
