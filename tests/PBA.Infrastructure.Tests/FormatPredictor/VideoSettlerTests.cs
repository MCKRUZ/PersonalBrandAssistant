using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The one writer of (video, day) result rows. It reads the reading list it is given, not the database, so a
// reading staged in the same save still counts; it never writes a day twice; and its publish basis comes
// from SettleBy, so a video whose metadata is gone still settles on the right dates.
public class VideoSettlerTests
{
    private static readonly TrackingThresholds T = new FormatPredictorTrackingOptions().ToThresholds();
    private static readonly DateTimeOffset Published = new(2026, 12, 1, 19, 0, 0, TimeSpan.Zero);
    private readonly InMemoryContextFactory _factory = new();

    private static CohortVideo NewVideo(DateTimeOffset? published = null, VideoTrackingStatus status = VideoTrackingStatus.Tracking,
        bool? likelyShort = false)
    {
        var video = new CohortVideo
        {
            VideoId = $"FIXTURE_v{Guid.NewGuid():N}", CohortChannelId = Guid.NewGuid(), FirstSeenAt = published ?? Published,
            Status = status, LikelyShort = likelyShort, Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(video, published ?? Published, T);
        return video;
    }

    private async Task<CohortVideo> SeedAsync(CohortVideo video, params object[] rows)
    {
        await using var db = _factory.CreateDbContext();
        db.Add(video);
        db.AddRange(rows);
        await db.SaveChangesAsync();
        return video;
    }

    private async Task<int> SettleAsync(CohortVideo video, DateTimeOffset now, TrackingThresholds? t = null,
        params ViewReading[] readings)
    {
        await using var db = _factory.CreateDbContext();
        var tracked = await db.CohortVideos.SingleAsync(v => v.Id == video.Id);
        var added = await new VideoSettler(db).SettleAsync(tracked, readings, t ?? T, now, default);
        await db.SaveChangesAsync();
        return added;
    }

    private CohortVideoOutcome Outcome(CohortVideo video, int day)
    {
        using var db = _factory.CreateDbContext();
        return db.CohortVideoOutcomes.AsNoTracking().Single(o => o.CohortVideoId == video.Id && o.Day == day);
    }

    private CohortVideo Reload(CohortVideo video)
    {
        using var db = _factory.CreateDbContext();
        return db.CohortVideos.AsNoTracking().Single(v => v.Id == video.Id);
    }

    [Fact]
    public async Task Settle_ReadingAddedButUnsaved_DatabaseQueryMisses_ReadingListHits()
    {
        var video = await SeedAsync(NewVideo());
        var now = Published.AddDays(7).AddHours(3);
        await using var db = _factory.CreateDbContext();
        var tracked = await db.CohortVideos.SingleAsync(v => v.Id == video.Id);
        db.CohortVideoSnapshots.Add(new CohortVideoSnapshot
        {
            CohortVideoId = video.Id, CapturedOn = QuotaDay.For(now), Views = 500, CapturedAt = now, Source = DataSource.Fixture,
        });

        Assert.Empty(await db.CohortVideoSnapshots.Where(s => s.CohortVideoId == video.Id).ToListAsync());
        var added = await new VideoSettler(db).SettleAsync(tracked, [new ViewReading(now, 500)], T, now, default);

        Assert.Equal(1, added);
        Assert.Equal(2, await db.SaveChangesAsync());
        var row = Outcome(video, 7);
        Assert.Equal(ReadingStatus.OnTime, row.Status);
        Assert.Equal(171, row.AgeHours);
    }

    [Fact]
    public async Task Settle_RowExistsInDatabase_WritesNothing()
    {
        var video = NewVideo();
        await SeedAsync(video, TrackingTestRows.Outcome(video.Id, 7), TrackingTestRows.Outcome(video.Id, 14));

        await using var db = _factory.CreateDbContext();
        var tracked = await db.CohortVideos.SingleAsync(v => v.Id == video.Id);
        var added = await new VideoSettler(db).SettleAsync(tracked, [], T, Published.AddDays(20), default);

        Assert.Equal(0, added);
        Assert.DoesNotContain(db.ChangeTracker.Entries<CohortVideoOutcome>(), e => e.State == EntityState.Added);
        Assert.Equal(VideoTrackingStatus.Finished, tracked.Status);
    }

    [Fact]
    public async Task Settle_RowAddedUnsaved_WritesNothing()
    {
        var video = await SeedAsync(NewVideo());
        await using var db = _factory.CreateDbContext();
        var tracked = await db.CohortVideos.SingleAsync(v => v.Id == video.Id);
        var settler = new VideoSettler(db);

        var first = await settler.SettleAsync(tracked, [], T, Published.AddDays(20), default);
        var second = await settler.SettleAsync(tracked, [], T, Published.AddDays(20), default);
        await db.SaveChangesAsync();

        Assert.Equal(2, first);
        Assert.Equal(0, second);
        Assert.Equal(2, db.CohortVideoOutcomes.AsNoTracking().Count(o => o.CohortVideoId == video.Id));
    }

    [Fact]
    public async Task Settle_LateReading_StoresRealAge()
    {
        var video = await SeedAsync(NewVideo());
        var captured = Published.AddDays(14).AddHours(26);

        await SettleAsync(video, captured, null, new ViewReading(captured, 900));

        var row = Outcome(video, 14);
        Assert.Equal(ReadingStatus.Late, row.Status);
        Assert.Equal(362, row.AgeHours);
    }

    [Fact]
    public async Task Settle_DeadlinePassedNoReading_MissingWithNullFlags_DueAtFromBasis()
    {
        var video = await SeedAsync(NewVideo());

        Assert.Equal(2, await SettleAsync(video, video.SettleBy));

        var late = Outcome(video, 14);
        Assert.Equal(ReadingStatus.Missing, late.Status);
        Assert.Equal(video.SettleBy.AddDays(-2), late.DueAt);
        Assert.Equal(video.EarlySettleBy.AddDays(-2), Outcome(video, 7).DueAt);
        Assert.Null(late.AgeHours);
        Assert.Null(late.ReachedLevel1);
        Assert.Null(late.ReachedLevel2);
        Assert.Null(late.ReachedLevel3);
        await using var db = _factory.CreateDbContext();
        Assert.Empty(db.CohortVideoMetadata.AsNoTracking());
    }

    [Fact]
    public async Task Settle_LevelsCopiedFromThresholds_FlagsFromViews()
    {
        var video = await SeedAsync(NewVideo());
        var captured = Published.AddDays(14).AddHours(3);

        await SettleAsync(video, captured, T with { Levels = [2_000, 12_000, 50_000] }, new ViewReading(captured, 12_000));

        var row = Outcome(video, 14);
        Assert.Equal((2_000, 12_000, 50_000), (row.Level1, row.Level2, row.Level3));
        Assert.Equal((true, true, false), (row.ReachedLevel1, row.ReachedLevel2, row.ReachedLevel3));
    }

    [Fact]
    public async Task Settle_EpochAndLikelyShortStored()
    {
        var published = new DateTimeOffset(2026, 11, 10, 19, 0, 0, TimeSpan.Zero);
        var shortVideo = await SeedAsync(NewVideo(published, likelyShort: true));
        var unknown = await SeedAsync(NewVideo(published, likelyShort: null));

        await SettleAsync(shortVideo, shortVideo.SettleBy);
        await SettleAsync(unknown, unknown.SettleBy);

        var row = Outcome(shortVideo, 14);
        Assert.True(row.CrossedEpochChange);
        Assert.Equal(new DateOnly(2026, 8, 27), row.EpochStartedOn);
        Assert.True(row.LikelyShort);
        Assert.Null(Outcome(unknown, 14).LikelyShort);
        Assert.Equal(DataSource.Fixture, row.Source);
    }

    [Fact]
    public async Task Settle_Day14Row_SetsFinished_OnlyFromTracking()
    {
        var tracking = await SeedAsync(NewVideo());
        var vanished = await SeedAsync(NewVideo(status: VideoTrackingStatus.Vanished));
        var earlyOnly = await SeedAsync(NewVideo());

        await SettleAsync(tracking, tracking.SettleBy);
        Assert.Equal(2, await SettleAsync(vanished, vanished.SettleBy));
        Assert.Equal(1, await SettleAsync(earlyOnly, earlyOnly.EarlySettleBy));

        Assert.Equal(VideoTrackingStatus.Finished, Reload(tracking).Status);
        Assert.Equal(VideoTrackingStatus.Vanished, Reload(vanished).Status);
        Assert.Equal(VideoTrackingStatus.Tracking, Reload(earlyOnly).Status);
    }

    [Fact]
    public void ApplyDeadlines_RecomputesBoth_ReturnsShift()
    {
        var video = NewVideo();
        Assert.Equal(Published.AddDays(16), video.SettleBy);
        Assert.Equal(Published.AddDays(9), video.EarlySettleBy);
        Assert.Equal(Published, VideoSettler.PublishBasis(video, T));

        var earlier = VideoSettler.ApplyDeadlines(video, Published.AddDays(-1), T);

        Assert.Equal(TimeSpan.FromHours(24), earlier);
        Assert.Equal(Published.AddDays(15), video.SettleBy);
        Assert.Equal(Published.AddDays(8), video.EarlySettleBy);
        Assert.Equal(TimeSpan.FromMinutes(30), VideoSettler.ApplyDeadlines(video, Published.AddDays(-1).AddMinutes(30), T));
    }
}
