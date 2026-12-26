using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.RetentionTestData;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The modelling run against real Postgres, end to end: every loader, store and writer must translate, the append-only
// trigger must not fire on anything the run writes, and a second run after scoring must add nothing. The same world
// runs on the in-memory provider in PBA.Application.Tests (ModellingRunnerTests).
public class ModellingPostgresTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime
{
    private const int Slots = 30;
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset TrainingEnrolled = Now.AddDays(-200);
    private static readonly DateTimeOffset FreezeRun = Now.AddDays(-100);
    private static readonly DateTimeOffset TestEnrolled = FreezeRun.AddDays(1);

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateContext();
        await TruncateAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static FormatPredictorSettingsView Settings() =>
        new FormatPredictorSettingsReader(Options(), new TestClock(Now)).Read() with
        {
            StratumTarget = Slots,
            Models = new ModelsSettingsView(21, 30, 21, 3, 7, 30, 5, 0.8, 10, 0.005, 280, 7, 20, 7),
        };

    [Fact]
    public async Task RunAsync_OnPostgres_FreezesPredictsAndScoresOnce()
    {
        await using (var seed = fixture.CreateContext())
        {
            Seed(seed);
            await seed.SaveChangesAsync();
        }
        var s = Settings();

        var froze = await RunAsync(s, FreezeRun);
        Assert.True(froze.Froze);
        Assert.Equal(80, froze.Snapshots);

        Assert.Equal(120, (await RunAsync(s, TestEnrolled.AddDays(29))).Predictions);
        Assert.Equal(40, (await RunAsync(s, TestEnrolled.AddDays(38))).Predictions);
        Assert.True((await RunAsync(s, TestEnrolled.AddDays(78 + 7 + 1))).Scored);
        Assert.Equal(ModellingEndings.NothingToDo, (await RunAsync(s, TestEnrolled.AddDays(90))).Ending);

        await using var read = fixture.CreateContext();
        var verdict = await read.FormatModelVerdicts.SingleAsync();
        Assert.Equal((20, 20), (verdict.TestChannels, verdict.ScoredChannels));
        Assert.Equal(20, await read.FormatVerdictChannels.CountAsync());
        var screen = await new GetFormatPredictorModels.Handler(read,
                new FormatPredictorSettingsReader(Options(), new TestClock(TestEnrolled.AddDays(90))))
            .Handle(new GetFormatPredictorModels.Query(), CancellationToken.None);
        Assert.True(screen.IsSuccess, string.Join("; ", screen.Errors));
    }

    private async Task<ModellingReport> RunAsync(FormatPredictorSettingsView s, DateTimeOffset now)
    {
        await using var db = fixture.CreateContext();
        return await ModellingRunner.RunAsync(db, s, now, CancellationToken.None);
    }

    private static void Seed(ApplicationDbContext db)
    {
        for (var f = 0; f < 2; f++)
        {
            var format = Format(Now.AddDays(-400));
            db.FormatDefinitions.Add(format);
            for (var c = 0; c < 20; c++)
            {
                AddChannel(db, format.Id, TrainingEnrolled, reached: c < 6 + f);
            }
            for (var c = 0; c < Slots - 20; c++)
            {
                AddChannel(db, format.Id, TestEnrolled, reached: c < 3);
            }
        }
    }

    // The shapes the real pipeline writes: a tracked enrolled channel with five finished videos, one a day from day 1.
    private static void AddChannel(ApplicationDbContext db, Guid formatId, DateTimeOffset at, bool reached)
    {
        var channel = Channel(formatId, at, CohortStatus.Enrolled);
        channel.EnrolledAt = at;
        channel.AgeAtEnrolmentDays = 30;
        channel.UploadsSeenAtEnrolment = 5;
        channel.UploadsPerWeekAtEnrolment = 2;
        db.CohortChannels.Add(channel);
        db.CohortChannelTracking.Add(new CohortChannelTracking
        {
            CohortChannelId = channel.Id, StartedAt = at, Source = DataSource.Fixture, UploadsChecksSucceeded = 62,
            WindowClosedAt = at.AddDays(62),
        });
        for (var i = 0; i < 5; i++)
        {
            var published = at.AddDays(1 + i);
            var due = published.AddDays(14);
            var video = new CohortVideo
            {
                VideoId = $"FIXTURE_V{Guid.NewGuid():N}", CohortChannelId = channel.Id, FirstSeenAt = published,
                SettleBy = due.AddDays(2), EarlySettleBy = published.AddDays(4), Status = VideoTrackingStatus.Finished,
                Source = DataSource.Fixture,
            };
            db.CohortVideos.Add(video);
            db.CohortVideoOutcomes.Add(new CohortVideoOutcome
            {
                CohortVideoId = video.Id, Day = 14, SettledAt = due, DueAt = due, Status = ReadingStatus.OnTime, AgeHours = 14 * 24,
                Level1 = 1_000, Level2 = 10_000, Level3 = 100_000, ReachedLevel1 = true, ReachedLevel2 = reached,
                ReachedLevel3 = false, Source = DataSource.Fixture,
            });
        }
    }
}
