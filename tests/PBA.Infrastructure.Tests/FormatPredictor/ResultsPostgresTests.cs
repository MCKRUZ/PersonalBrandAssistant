using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using Xunit.Abstractions;
using static PBA.Infrastructure.Tests.FormatPredictor.RetentionTestData;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The results loader against real Postgres: its joins and the latest-decision read must translate, and give the
// same page as the in-memory provider. The page is computed on request, so its time over a large cohort is measured.
public class ResultsPostgresTests(ChannelAnalyticsDbFixture fixture, ITestOutputHelper output)
    : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Enrolled = Now.AddDays(-91);

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateContext();
        await TruncateAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static Task<FormatPredictorResultsDto> RunAsync(ApplicationDbContext db) =>
        new GetFormatPredictorResults.Handler(db, new FormatPredictorSettingsReader(Options(), new TestClock(Now)))
            .Handle(new GetFormatPredictorResults.Query(), CancellationToken.None)
            .ContinueWith(t => t.Result.Value!, TaskScheduler.Default);

    [Fact]
    public async Task Loader_OnPostgres_MatchesInMemory()
    {
        var rows = Cohort();
        await using (var pg = fixture.CreateContext())
        {
            pg.AddRange(rows);
            await pg.SaveChangesAsync();
        }

        await using var memory = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        memory.AddRange(Cohort(rows));
        await memory.SaveChangesAsync();

        await using var read = fixture.CreateContext();
        var onPostgres = await RunAsync(read);
        var inMemory = await RunAsync(memory);

        Assert.Equal(8, onPostgres.Funnel.Overall.Found);
        Assert.Equal((2, 1, 1), (onPostgres.B0.Headline.Successes, onPostgres.B0.Headline.Failures, onPostgres.Funnel.Overall.TooOld));
        Assert.Equal(1, onPostgres.Funnel.Overall.Outcomes.Overdue);
        Assert.Equal(JsonSerializer.Serialize(inMemory), JsonSerializer.Serialize(onPostgres));
    }

    [Fact]
    [Trait("Category", "Slow")]
    public async Task Request_HundredThousandFoundChannels_StaysQuick()
    {
        await using (var db = fixture.CreateContext())
        {
            var formats = Enumerable.Range(0, 6).Select(_ => Format(Now.AddDays(-400))).ToList();
            var channel = Channel(formats[0].Id, Enrolled, CohortStatus.Rejected);
            var template = RejectedBy(channel, EnrolmentRule.StratumCapacity);
            db.AddRange([.. formats, channel, template]);
            await db.SaveChangesAsync();
            await BulkAsync(db, template.Id, rejected: 89_999, enrolled: 10_000);
        }

        await using var read = fixture.CreateContext();
        var clock = Stopwatch.StartNew();
        var dto = await RunAsync(read);
        clock.Stop();

        output.WriteLine($"100,000 found channels, 10,000 enrolled, 50,000 videos: {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(100_000, dto.Funnel.Overall.Found);
        Assert.Equal(90_000, dto.Funnel.Overall.FormatFull);
        Assert.Equal(10_000, dto.B0.Headline.N);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"took {clock.Elapsed}");
    }

    // Each kind of row the pipeline writes is copied from a template, so the stored JSON is exactly the app's.
    // Stored numbers: CohortStatus Rejected 3 and Enrolled 2, EnrolmentOutcome Rejected 1, ReadingStatus OnTime 0,
    // DataSource Fixture 1, VideoTrackingStatus Finished 1.
    private static Task BulkAsync(ApplicationDbContext db, Guid templateDecision, int rejected, int enrolled) =>
        db.Database.ExecuteSqlRawAsync(
            """
            WITH f AS (SELECT "Id", row_number() OVER (ORDER BY "Key") - 1 AS n FROM "FormatDefinitions"),
            rc AS (
                INSERT INTO "CohortChannels" ("Id", "ChannelId", "StratumFormatId", "Status", "FirstFoundAt", "ReusedAccount",
                    "EvaluationCount", "Source")
                SELECT gen_random_uuid(), 'FIXTURE_PR' || g, f."Id", 3, {0}, false, 1, 1
                FROM generate_series(1, {2}) g JOIN f ON f.n = g % 6
                RETURNING "Id"),
            rd AS (
                INSERT INTO "EnrolmentDecisions" ("Id", "CohortChannelId", "DecidedAt", "Outcome", "Reasons", "RulesVersion", "Source")
                SELECT gen_random_uuid(), rc."Id", {0}, 1, (SELECT "Reasons" FROM "EnrolmentDecisions" WHERE "Id" = {4}), 'test', 1
                FROM rc),
            ec AS (
                INSERT INTO "CohortChannels" ("Id", "ChannelId", "StratumFormatId", "Status", "FirstFoundAt", "EnrolledAt",
                    "AgeAtEnrolmentDays", "UploadsSeenAtEnrolment", "UploadsPerWeekAtEnrolment", "ReusedAccount", "EvaluationCount", "Source")
                SELECT gen_random_uuid(), 'FIXTURE_PE' || g, f."Id", 2, {0}, {0}, 30, 5, 2, false, 1, 1
                FROM generate_series(1, {3}) g JOIN f ON f.n = g % 6
                RETURNING "Id"),
            et AS (
                INSERT INTO "CohortChannelTracking" ("CohortChannelId", "StartedAt", "Source", "UploadsChecksSucceeded",
                    "UploadsChecksFailed", "WindowClosedAt", "ConsecutiveMisses")
                SELECT "Id", {0}, 1, 62, 0, {1}, 0 FROM ec),
            ev AS (
                INSERT INTO "CohortVideos" ("Id", "VideoId", "CohortChannelId", "FirstSeenAt", "SettleBy", "EarlySettleBy", "Status",
                    "ConsecutiveMisses", "PublishTimeMismatch", "LikelyShort", "Source")
                SELECT gen_random_uuid(), 'FIXTURE_PV' || ec."Id" || '_' || k, ec."Id", {0}, {0}, {0}, 1, 0, false, k % 2 = 0, 1
                FROM ec CROSS JOIN generate_series(1, 5) k
                RETURNING "Id")
            INSERT INTO "CohortVideoOutcomes" ("CohortVideoId", "Day", "SettledAt", "DueAt", "Status", "AgeHours", "Level1", "Level2",
                "Level3", "ReachedLevel1", "ReachedLevel2", "ReachedLevel3", "CrossedEpochChange", "Source")
            SELECT ev."Id", d.day, {0}, {0}, 0, d.day * 24, 1000, 10000, 100000, true, random() < 0.2, false, false, 1
            FROM ev CROSS JOIN (VALUES (14), (3)) d(day);
            """,
            Enrolled, Enrolled.AddDays(62), rejected, enrolled, templateDecision);

    private static EnrolmentDecision RejectedBy(CohortChannel channel, EnrolmentRule failed)
    {
        var order = EnrolmentRules.EvaluationOrder.ToList();
        return new EnrolmentDecision
        {
            CohortChannelId = channel.Id, DecidedAt = channel.FirstFoundAt, Outcome = EnrolmentOutcome.Rejected,
            RulesVersion = "test", Source = channel.Source,
            Reasons = [.. order.Select((rule, i) => new EnrolmentReasonResult(rule,
                rule == failed ? RuleResult.Failed : i < order.IndexOf(failed) ? RuleResult.Passed : RuleResult.NotEvaluated))],
        };
    }

    private static CohortChannel EnrolledChannel(Guid format)
    {
        var channel = Channel(format, Enrolled, CohortStatus.Enrolled);
        channel.EnrolledAt = Enrolled;
        channel.UploadsSeenAtEnrolment = 5;
        channel.UploadsPerWeekAtEnrolment = 2;
        return channel;
    }

    /// <summary>Two successes, a failure, a missing result, an overdue channel, a rejected one, a candidate and a
    /// channel that vanished before evaluation. Passing earlier rows copies their keys, for a second provider.</summary>
    private static object[] Cohort(object[]? copyOf = null)
    {
        if (copyOf is not null)
        {
            return [.. copyOf.Select(Copy)];
        }

        var format = Format(Now.AddDays(-400));
        var rows = new List<object> { format };
        foreach (var reached in new bool?[] { true, true, false, null })
        {
            var channel = EnrolledChannel(format.Id);
            var tracking = Tracking(channel, Enrolled);
            tracking.UploadsChecksSucceeded = 62;
            tracking.WindowClosedAt = Enrolled.AddDays(62);
            var video = Video(channel, Enrolled.AddDays(1), VideoTrackingStatus.Finished);
            var due = Enrolled.AddDays(15);
            var day14 = new CohortVideoOutcome
            {
                CohortVideoId = video.Id, Day = 14, SettledAt = due, DueAt = due,
                Status = reached is null ? ReadingStatus.Missing : ReadingStatus.OnTime, AgeHours = reached is null ? null : 336,
                Level1 = 1_000, Level2 = 10_000,
                Level3 = 100_000, ReachedLevel1 = reached is null ? null : true, ReachedLevel2 = reached,
                ReachedLevel3 = reached is null ? null : false, Source = video.Source,
            };
            rows.AddRange([channel, tracking, video, day14, Outcome(video, 3, Enrolled.AddDays(4))]);
        }

        var overdue = EnrolledChannel(format.Id);
        var rejected = Channel(format.Id, Enrolled, CohortStatus.Rejected);
        rows.AddRange([overdue, rejected, RejectedBy(rejected, EnrolmentRule.Age),
            Channel(format.Id, Enrolled), Channel(format.Id, Enrolled, CohortStatus.Vanished)]);
        return [.. rows];
    }

    // A shallow copy through JSON keeps every key and value; the in-memory provider needs instances of its own.
    private static object Copy(object row) => JsonSerializer.Deserialize(JsonSerializer.Serialize(row, row.GetType()), row.GetType())!;
}
