using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.ExistenceSweepTestRows;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Plan gap 2 as decided on 2026-12-23: the sweep's stats read covers videos still being tracked, not only finished
/// ones, so a video whose daily reads were starved past the recheck interval is still confirmed before its data ages
/// out. The sweep still writes no outcome; its reading is stored like tracking's and counts through tracking.
/// </summary>
public sealed class ExistenceSweepTrackingVideoTests
{
    private readonly ExistenceSweepTestRows _rows = new();
    private TrackingTestHarness H => _rows.H;

    [Fact]
    public async Task ExistenceSweep_StaleTrackingVideo_StatsRead_ConfirmedAndSnapshotted_NoOutcome()
    {
        var synthetic = V("tracking");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        _rows.Finished(a, synthetic, Stale, Stale, Fresh, Fresh, VideoTrackingStatus.Tracking);
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        var result = await _rows.SweepAsync(source);

        var video = H.Video(synthetic.VideoId);
        Assert.Equal(1, result.VideosRefreshed);
        Assert.Equal(synthetic.VideoId, Assert.Single(Assert.Single(source.StatsBatches)));
        Assert.Equal(Start, video.LastConfirmedAt);
        Assert.Equal(VideoTrackingStatus.Tracking, video.Status);
        Assert.Equal(Start, Assert.Single(H.Snapshots(synthetic.VideoId)).CapturedAt);
        Assert.Empty(H.All<CohortVideoOutcome>());
    }

    // The answer that creates a tracked video's metadata row sets its deadlines from the stats publish time and
    // flags a shift over one hour, whichever step gets that answer first.
    [Theory]
    [InlineData(-180, true)]
    [InlineData(-30, false)]
    public async Task ExistenceSweep_FirstStatsAnswerForTrackingVideo_MovesDeadlines_FlagsShiftOverOneHour(
        int listedSkewMinutes, bool flagged)
    {
        var synthetic = V("skewed") with { ListedPublishSkew = TimeSpan.FromMinutes(listedSkewMinutes) };
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var seeded = H.TrackedVideo(a, synthetic, Start.AddDays(-40));
        var expected = new CohortVideo { VideoId = synthetic.VideoId };
        VideoSettler.ApplyDeadlines(expected, synthetic.PublishedAt, H.T);

        await _rows.SweepAsync(H.Fixture(world));

        var video = H.Video(synthetic.VideoId);
        Assert.NotEqual(seeded.SettleBy, video.SettleBy);
        Assert.Equal(expected.SettleBy, video.SettleBy);
        Assert.Equal(expected.EarlySettleBy, video.EarlySettleBy);
        Assert.Equal(flagged, video.PublishTimeMismatch);
        Assert.Equal(synthetic.PublishedAt, Assert.Single(H.All<CohortVideoMetadata>()).PublishedAt);
    }

    // Only the answer that creates the metadata row can flag: a later answer whose publish time moved still moves
    // the deadlines, but the flag stays as the first answer left it.
    [Fact]
    public async Task ExistenceSweep_LaterStatsAnswerForTrackingVideo_MovesDeadlines_NeverFlags()
    {
        var synthetic = V("moved");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var seeded = _rows.Finished(a, synthetic, Stale, Stale, Fresh, Fresh, VideoTrackingStatus.Tracking);
        var earlier = synthetic.PublishedAt.AddHours(-3);
        H.Update(db => db.CohortVideoMetadata.Find(seeded.Id)!, m => m.PublishedAt = earlier);
        H.Update(db => db.CohortVideos.Find(seeded.Id)!, v => VideoSettler.ApplyDeadlines(v, earlier, H.T));
        var expected = new CohortVideo { VideoId = synthetic.VideoId };
        VideoSettler.ApplyDeadlines(expected, synthetic.PublishedAt, H.T);

        await _rows.SweepAsync(H.Fixture(world));

        var video = H.Video(synthetic.VideoId);
        Assert.Equal(expected.SettleBy, video.SettleBy);
        Assert.False(video.PublishTimeMismatch);
    }

    // A finished video's outcomes are written, so its deadlines are history: the sweep leaves them as they are.
    [Fact]
    public async Task ExistenceSweep_FirstStatsAnswerForFinishedVideo_DeadlinesUntouched()
    {
        var synthetic = V("done") with { ListedPublishSkew = TimeSpan.FromHours(-3) };
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var seeded = H.TrackedVideo(a, synthetic, Start.AddDays(-40));
        H.Update(db => db.CohortVideos.Find(seeded.Id)!, v => v.Status = VideoTrackingStatus.Finished);

        await _rows.SweepAsync(H.Fixture(world));

        var video = H.Video(synthetic.VideoId);
        Assert.Equal(seeded.SettleBy, video.SettleBy);
        Assert.Equal(seeded.EarlySettleBy, video.EarlySettleBy);
        Assert.False(video.PublishTimeMismatch);
        Assert.Single(H.All<CohortVideoMetadata>());
    }

    // The sweep's reading on the due day counts exactly as tracking's own reading would have: the control run has
    // tracking take that reading itself, and both outcomes must match.
    [Fact]
    public async Task ExistenceSweep_ReadingOnTheDueDay_SettlesLikeTrackingsOwnReading()
    {
        var swept = await Day14OutcomeAsync(sweepTakesTheReading: true);
        var control = await Day14OutcomeAsync(sweepTakesTheReading: false);

        Assert.Equal(ReadingStatus.OnTime, swept.Status);
        Assert.Equal(14 * 24 + 2, swept.AgeHours);
        Assert.Equal((control.Status, control.AgeHours, control.ReachedLevel1, control.ReachedLevel2, control.ReachedLevel3),
            (swept.Status, swept.AgeHours, swept.ReachedLevel1, swept.ReachedLevel2, swept.ReachedLevel3));
    }

    private static async Task<CohortVideoOutcome> Day14OutcomeAsync(bool sweepTakesTheReading)
    {
        var rows = new ExistenceSweepTestRows();
        var h = rows.H;
        h.Configure(new FormatPredictorTrackingOptions { ExistenceRecheckDays = 2 });
        var synthetic = Video("due", Start.AddDays(-14).AddHours(-2), views: 10_000);
        var world = World(Channel("a", synthetic));
        var a = rows.Enrolled(world, "a", Fresh, Fresh);
        var seeded = h.TrackedVideo(a, synthetic);
        h.Update(db => db.CohortVideos.Find(seeded.Id)!, v => v.LastConfirmedAt = Start.AddDays(-3));

        if (sweepTakesTheReading)
        {
            await rows.SweepAsync(h.Fixture(world));
            Assert.Null(h.Outcome(synthetic.VideoId, 14));
            h.Clock.Advance(TimeSpan.FromDays(1));
            var later = World(Channel("a", synthetic with { Views = 50_000 }));
            await h.RunAsync(h.Fixture(later));
        }
        else
        {
            await h.RunAsync(h.Fixture(world));
        }

        return h.Outcome(synthetic.VideoId, 14) ?? throw new InvalidOperationException("no day-14 outcome");
    }

    [Fact]
    public async Task ExistenceSweep_TrackingVideoReadToday_NotReadAgain()
    {
        var synthetic = V("readtoday");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var video = _rows.Finished(a, synthetic, Stale, Stale, Fresh, Fresh, VideoTrackingStatus.Tracking);
        H.Seed(new CohortVideoSnapshot
        {
            CohortVideoId = video.Id, CapturedOn = QuotaDay.For(Start), Views = 1, CapturedAt = Start.AddHours(-1),
            Source = DataSource.Fixture,
        });
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        await _rows.SweepAsync(source);

        Assert.Empty(source.StatsBatches);
    }

    // An absence is tracking's to confirm: a stats omission only queues that check, and the sweep leaves it there.
    [Fact]
    public async Task ExistenceSweep_AbsentTrackingVideo_LeftToTrackingsConfirmCheck()
    {
        var synthetic = V("absent");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var video = _rows.Finished(a, synthetic, Stale, Stale, Fresh, Fresh, VideoTrackingStatus.Tracking);
        H.Update(db => db.CohortVideos.Find(video.Id)!, v => v.AbsentSince = Start.AddDays(-1));
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        await _rows.SweepAsync(source);

        Assert.Empty(source.StatsBatches);
    }
}
