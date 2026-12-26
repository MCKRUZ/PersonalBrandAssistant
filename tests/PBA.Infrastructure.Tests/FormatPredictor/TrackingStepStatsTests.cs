using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The stats bucket of the tracking step: a returned video is "seen" and gets one snapshot a day, written in the
// same save as any result row it settles; an omitted one is only marked absent (stats never count a miss);
// results are keyed by ID; and when the bucket runs short, the most urgent readings go first.
public class TrackingStepStatsTests
{
    private readonly TrackingTestHarness _h = new();

    private sealed class CountSavesWithReadingAndRow : SaveChangesInterceptor
    {
        public int Saves { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            if (tracker.Entries<CohortVideoSnapshot>().Any(e => e.State == EntityState.Added)
                && tracker.Entries<CohortVideoOutcome>().Any(e => e.State == EntityState.Added))
            {
                Saves++;
            }

            return ValueTask.FromResult(result);
        }
    }

    private (SyntheticWorld World, CohortChannel Channel) OneChannel(params SyntheticVideo[] videos)
    {
        var world = World(Channel("A", videos));
        return (world, _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-30)));
    }

    // Shared work starved, so a stats omission is not followed by a confirm check in the same pass.
    private IPublicChannelDataSource SharedStarved(IPublicChannelDataSource inner)
    {
        _h.Configure(quota: new FormatPredictorQuotaOptions { SharedDailyUnits = 0 });
        return _h.Metered(inner);
    }

    [Fact]
    public async Task Stats_SnapshotSave_SetsLastConfirmedAtEqualToCapturedAt()
    {
        var synthetic = Video("1", Start.AddDays(-2));
        var (world, channel) = OneChannel(synthetic);
        _h.TrackedVideo(channel, synthetic);

        var result = await _h.RunAsync(_h.Fixture(world));

        var snapshot = Assert.Single(_h.Snapshots(synthetic.VideoId));
        var video = _h.Video(synthetic.VideoId);
        Assert.Equal(Start, snapshot.CapturedAt);
        Assert.Equal(QuotaDay.For(Start), snapshot.CapturedOn);
        Assert.Equal(snapshot.CapturedAt, video.LastConfirmedAt);
        Assert.Equal(Start, video.LastSeenAt);
        Assert.Equal(1, result.Readings);
    }

    [Fact]
    public async Task Stats_SecondPassSameQuotaDay_NoCallNoSnapshot()
    {
        var synthetic = Video("1", Start.AddDays(-2));
        var (world, channel) = OneChannel(synthetic);
        _h.TrackedVideo(channel, synthetic);
        await _h.RunAsync(_h.Fixture(world));

        _h.Clock.Advance(TimeSpan.FromHours(6));
        var second = new RecordingPublicChannelDataSource(_h.Fixture(world));
        var result = await _h.RunAsync(second);

        Assert.Empty(second.StatsBatches);
        Assert.Equal(0, result.Readings);
        Assert.Single(_h.Snapshots(synthetic.VideoId));
    }

    [Fact]
    public async Task Tracking_SettlingReadingAndDayRowInOneSave_OnTime()
    {
        var synthetic = Video("1", Start.AddDays(-7).AddHours(-3));
        var (world, channel) = OneChannel(synthetic);
        _h.TrackedVideo(channel, synthetic);
        var saves = new CountSavesWithReadingAndRow();

        var result = await _h.RunAsync(_h.Fixture(world), saves);

        Assert.Equal(1, saves.Saves);
        var row = _h.Outcome(synthetic.VideoId, 7);
        Assert.NotNull(row);
        Assert.Equal(ReadingStatus.OnTime, row.Status);
        Assert.Equal(171.0, row.AgeHours);
        Assert.Equal(1, result.OutcomesWritten);
    }

    [Theory]
    [InlineData(-1440, true)]
    [InlineData(30, false)]
    public async Task Stats_FirstResponse_RecomputesSettleBy_FlagsMismatchOverOneHour(int skewMinutes, bool flagged)
    {
        var published = Start.AddDays(-3);
        var synthetic = Video("1", published) with { ListedPublishSkew = TimeSpan.FromMinutes(skewMinutes) };
        var (world, channel) = OneChannel(synthetic);
        var listed = _h.TrackedVideo(channel, synthetic);

        await _h.RunAsync(_h.Fixture(world));

        var video = _h.Video(synthetic.VideoId);
        Assert.Equal(published.AddDays(16), video.SettleBy);
        Assert.Equal(published.AddDays(9), video.EarlySettleBy);
        Assert.Equal(TimeSpan.FromMinutes(Math.Abs(skewMinutes)), (video.SettleBy - listed.SettleBy).Duration());
        Assert.Equal(flagged, video.PublishTimeMismatch);
        Assert.Equal(published, Assert.Single(_h.All<CohortVideoMetadata>()).PublishedAt);

        // A later response re-applies deadlines from the stored time and never re-flags.
        _h.Update(db => db.CohortVideos.Single(), v => v.PublishTimeMismatch = false);
        _h.Clock.Advance(TimeSpan.FromDays(1));
        await _h.RunAsync(_h.Fixture(world));
        Assert.False(_h.Video(synthetic.VideoId).PublishTimeMismatch);
    }

    [Fact]
    public async Task Stats_Omitted_SetsAbsentSince_NoSnapshot_NoMiss()
    {
        var synthetic = Video("1", Start.AddDays(-2));
        var (world, channel) = OneChannel(synthetic);
        _h.TrackedVideo(channel, synthetic);
        var behaviour = new FixtureSourceBehaviour { StatsWithheldVideoIds = new HashSet<string> { synthetic.VideoId } };

        var result = await _h.RunAsync(SharedStarved(_h.Fixture(world, behaviour)));

        var video = _h.Video(synthetic.VideoId);
        Assert.Equal(Start, video.AbsentSince);
        Assert.Equal(0, video.ConsecutiveMisses);
        Assert.Null(video.LastMissAt);
        Assert.Null(video.LastSeenAt);
        Assert.Empty(_h.Snapshots(synthetic.VideoId));
        Assert.Equal(1, result.Omitted);
        Assert.Equal(VideoTrackingStatus.Tracking, video.Status);
    }

    [Theory]
    [InlineData(AllOmittedBatchMode.EmptyList)]
    [InlineData(AllOmittedBatchMode.NotFound)]
    public async Task Stats_NotFoundOrEmpty_AllOmitted_BothModes(AllOmittedBatchMode mode)
    {
        var gone = Start.AddHours(-1);
        var first = Video("1", Start.AddDays(-2)) with { VanishedAt = gone };
        var second = Video("2", Start.AddDays(-2)) with { VanishedAt = gone };
        var (world, channel) = OneChannel(first, second);
        _h.TrackedVideo(channel, first);
        _h.TrackedVideo(channel, second);

        var result = await _h.RunAsync(SharedStarved(_h.Fixture(world, new FixtureSourceBehaviour { AllOmittedBatch = mode })));

        Assert.Equal(2, result.Omitted);
        Assert.Null(result.StatsStopCode);
        Assert.All(_h.All<CohortVideo>(), v => Assert.Equal(Start, v.AbsentSince));
        Assert.All(_h.All<CohortVideo>(), v => Assert.Equal(0, v.ConsecutiveMisses));
        Assert.Empty(_h.All<CohortVideoSnapshot>());
    }

    [Fact]
    public async Task Stats_ReturnedAfterOmission_ClearsAbsentSinceAndMisses()
    {
        var synthetic = Video("1", Start.AddDays(-2));
        var (world, channel) = OneChannel(synthetic);
        _h.TrackedVideo(channel, synthetic);
        var lastMiss = Start.AddDays(-1);
        _h.Update(db => db.CohortVideos.Single(), v =>
        {
            v.AbsentSince = Start.AddDays(-1).AddHours(-2);
            v.ConsecutiveMisses = 1;
            v.LastMissAt = lastMiss;
        });

        await _h.RunAsync(_h.Fixture(world));

        var video = _h.Video(synthetic.VideoId);
        Assert.Null(video.AbsentSince);
        Assert.Equal(0, video.ConsecutiveMisses);
        Assert.Equal(lastMiss, video.LastMissAt);
        Assert.Equal(Start, video.LastSeenAt);
    }

    [Fact]
    public async Task Stats_LikelyShortFromDuration()
    {
        var shortVideo = Video("1", Start.AddDays(-2)) with { DurationSeconds = 60 };
        var longVideo = Video("2", Start.AddDays(-2)) with { DurationSeconds = 600 };
        var (world, channel) = OneChannel(shortVideo, longVideo);
        _h.TrackedVideo(channel, shortVideo);
        _h.TrackedVideo(channel, longVideo);

        await _h.RunAsync(_h.Fixture(world));

        Assert.True(_h.Video(shortVideo.VideoId).LikelyShort);
        Assert.False(_h.Video(longVideo.VideoId).LikelyShort);
        var metadata = _h.All<CohortVideoMetadata>().Single(m => m.CohortVideoId == _h.Video(shortVideo.VideoId).Id);
        Assert.Equal(60, metadata.DurationSeconds);
    }

    [Fact]
    public async Task Stats_Batches50_KeyedById()
    {
        var videos = Enumerable.Range(0, 60).Select(i => Video($"{i:D3}", Start.AddDays(-2).AddMinutes(i))).ToArray();
        var (_, channel) = OneChannel(videos);
        foreach (var video in videos)
        {
            _h.TrackedVideo(channel, video);
        }

        var views = videos.Select((v, i) => (v.VideoId, Views: 1_000L + i)).ToDictionary(p => p.VideoId, p => p.Views);
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetVideoStats = ids => Task.FromResult(Result<IReadOnlyList<VideoStats>>.Success([.. ids.Reverse()
                .Select(id => new VideoStats(id, videos.Single(v => v.VideoId == id).PublishedAt, 600, views[id], null, null))])),
        };
        var recording = new RecordingPublicChannelDataSource(scripted);

        await _h.RunAsync(recording);

        Assert.Equal([50, 10], recording.StatsBatches.Select(b => b.Count));
        foreach (var video in videos)
        {
            Assert.Equal(views[video.VideoId], Assert.Single(_h.Snapshots(video.VideoId)).Views);
        }
    }

    [Fact]
    public async Task Tracking_BatchStatsStarved_UrgentReadingsDoneFirst()
    {
        // 20 are within two days of their day-7 deadline (urgent); 40 are young; one is past both deadlines.
        var urgent = Enumerable.Range(0, 20).Select(i => Video($"u{i:D2}", Start.AddDays(-8).AddMinutes(-i)));
        var young = Enumerable.Range(0, 40).Select(i => Video($"y{i:D2}", Start.AddDays(-1).AddMinutes(-i)));
        var expired = Video("old", Start.AddDays(-20));
        var all = urgent.Concat(young).ToArray();
        var (world, channel) = OneChannel([.. all, expired]);
        var rows = all.Select(v => _h.TrackedVideo(channel, v)).ToList();
        _h.TrackedVideo(channel, expired);
        _h.Configure(quota: new FormatPredictorQuotaOptions { BatchGetStatsDailyCalls = 1 });
        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world));

        var result = await _h.RunAsync(_h.Metered(recording));

        var expected = TrackingPlanner.OrderStats(
            [.. rows.Select(v => new StatsCandidate(v.Id, v.VideoId, v.EarlySettleBy, v.SettleBy, false))], 2, Start)
            .Take(50).Select(c => c.VideoId).ToHashSet();
        var batch = Assert.Single(recording.StatsBatches);
        Assert.Equal(expected, batch.ToHashSet());
        Assert.All(urgent, v => Assert.Contains(v.VideoId, batch));
        Assert.NotNull(result.StatsStopCode);
        Assert.Equal(50, result.Readings);

        // Shared work and the settle pass still ran.
        Assert.Equal(1, result.UploadsChecksSucceeded);
        Assert.Equal(ReadingStatus.Missing, _h.Outcome(expired.VideoId, 14)?.Status);
        Assert.Equal(ReadingStatus.Missing, _h.Outcome(expired.VideoId, 7)?.Status);
    }
}
