using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Plan 3.3 failure isolation, with every reading pinned at 3 h past the publish time of day: a missed day
// costs one video one status step and nothing else; a failing call, save or channel touches only itself; a
// quota stop ends one bucket without half-written rows; and a restart neither loses nor duplicates a day row.
public class TrackingStepFailureTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(3);
    private readonly TrackingTestHarness _h = new();

    /// <summary>Published so that the pass on Start + passIndex days reads it at exactly 14 d 3 h.</summary>
    private static SyntheticVideo DueOnPass(string id, int passIndex) => Video(id, Start.AddDays(passIndex - 14) - Offset);

    private sealed class ThrowOnSnapshotFor(Guid videoId) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<CohortVideoSnapshot>()
                .Any(e => e.State == EntityState.Added && e.Entity.CohortVideoId == videoId)
                ? throw new InvalidOperationException("simulated save failure for one video")
                : ValueTask.FromResult(result);
    }

    private sealed class FailUploadsOnce(IPublicChannelDataSource inner, string playlistId) : IPublicChannelDataSource
    {
        private bool _failed;

        public DataSource Source => inner.Source;
        public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct) => inner.SearchVideosAsync(request, ct);
        public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
            inner.GetChannelsAsync(ids, ct);
        public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
            inner.GetVideoStatsAsync(ids, ct);
        public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
            inner.GetVideoDetailsAsync(ids, ct);

        public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct)
        {
            if (uploadsPlaylistId != playlistId || _failed)
            {
                return inner.GetUploadsPageAsync(uploadsPlaylistId, pageToken, ct);
            }

            _failed = true;
            return Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(PublicChannelErrorCodes.Upstream));
        }
    }

    // Stands in for one database failure on the first channel metadata read of the run, which is the staging of
    // the returned channel's refresh in the first channel check phase.
    private sealed class ThrowOnFirstChannelMetadataRead : IMaterializationInterceptor
    {
        public bool Thrown { get; private set; }

        public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
        {
            if (entity is not CohortChannelMetadata || Thrown)
            {
                return entity;
            }

            Thrown = true;
            throw new InvalidOperationException("simulated metadata read failure");
        }
    }

    private (SyntheticWorld World, CohortChannel Channel) Tracked(params SyntheticVideo[] videos)
    {
        var world = World(Channel("A", videos));
        var channel = _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-40));
        foreach (var video in videos)
        {
            _h.TrackedVideo(channel, video);
        }

        return (world, channel);
    }

    [Fact]
    public async Task Tracking_OneMissedDay_SettlesLate_OthersUnaffected()
    {
        var hit = DueOnPass("hit", 4);
        var other = DueOnPass("other", 5);
        var (world, _) = Tracked(hit, other);

        await _h.PassDaily(() => _h.Fixture(world), 7, new HashSet<int> { 4 });

        var late = _h.Outcome(hit.VideoId, 14);
        Assert.Equal(ReadingStatus.Late, late?.Status);
        Assert.Equal(363.0, late?.AgeHours);
        Assert.Equal(ReadingStatus.OnTime, _h.Outcome(other.VideoId, 14)?.Status);
        Assert.Equal(339.0, _h.Outcome(other.VideoId, 14)?.AgeHours);
    }

    [Fact]
    public async Task Tracking_TwoMissedDays_SettlesMissing_Counted()
    {
        var first = DueOnPass("first", 4);
        var second = DueOnPass("second", 5);
        var (world, _) = Tracked(first, second);

        await _h.PassDaily(() => _h.Fixture(world), 7, new HashSet<int> { 4, 5 });

        var missing = _h.Outcome(first.VideoId, 14);
        Assert.Equal(ReadingStatus.Missing, missing?.Status);
        Assert.Null(missing?.AgeHours);
        Assert.Equal(ReadingStatus.Late, _h.Outcome(second.VideoId, 14)?.Status);
    }

    [Fact]
    public async Task Tracking_FailedChannel_CoverageCountsIt_OthersWritten_CaughtUpNextDay()
    {
        var a = Video("a", Start.AddDays(-2));
        var b = Video("b", Start.AddDays(-2));
        var world = World(Channel("A", a), Channel("B", b));
        _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-10));
        _h.EnrolledChannel(world, "FIXTURE_UCB", Start.AddDays(-10));

        var result = await _h.RunAsync(new FailUploadsOnce(_h.Fixture(world), "FIXTURE_UUA"));

        Assert.Equal(1, result.UploadsChecksFailed);
        Assert.Equal(1, _h.Tracking("FIXTURE_UCA")!.UploadsChecksFailed);
        Assert.Equal(1, _h.Tracking("FIXTURE_UCB")!.UploadsChecksSucceeded);
        Assert.Equal([b.VideoId], _h.All<CohortVideo>().Select(v => v.VideoId));

        _h.Clock.Advance(TimeSpan.FromDays(1));
        await _h.RunAsync(_h.Fixture(world));
        Assert.Equal(1, _h.Tracking("FIXTURE_UCA")!.UploadsChecksSucceeded);
        Assert.Equal(2, _h.All<CohortVideo>().Count);
    }

    [Fact]
    public async Task Tracking_SaveFailsForOneVideo_OnlyThatVideoSkipped()
    {
        var videos = new[] { Video("1", Start.AddDays(-2)), Video("2", Start.AddDays(-2)), Video("3", Start.AddDays(-2)) };
        Tracked(videos);
        var bad = _h.Video(videos[1].VideoId);

        var result = await _h.RunAsync(_h.Fixture(World(Channel("A", videos))), new ThrowOnSnapshotFor(bad.Id));

        Assert.Equal(2, result.Readings);
        Assert.Empty(_h.Snapshots(videos[1].VideoId));
        // Only the stats staging writes these two, so their absence shows the failed save left nothing behind.
        Assert.DoesNotContain(_h.All<CohortVideoMetadata>(), m => m.CohortVideoId == bad.Id);
        Assert.Null(_h.Video(videos[1].VideoId).LikelyShort);
        Assert.Single(_h.Snapshots(videos[0].VideoId));
        Assert.Single(_h.Snapshots(videos[2].VideoId));
    }

    [Fact]
    public async Task Tracking_ReturnedChannelStagingThrows_ChannelSkipped_RestOfRunAndSettlePassStillRun()
    {
        var late = Video("late", Start.AddDays(-29));
        var (world, channel) = Tracked(late);
        var yesterday = Start.AddDays(-1);
        _h.Seed(new CohortChannelTracking
        {
            CohortChannelId = channel.Id, StartedAt = yesterday.AddDays(-5), Source = DataSource.Fixture,
            AbsentSince = yesterday, LastChannelCheckOn = QuotaDay.For(yesterday),
        });

        var failure = new ThrowOnFirstChannelMetadataRead();
        await _h.RunAsync(_h.Fixture(world), _h.Factory.CreateDbContext(b => b.AddInterceptors(failure)));

        Assert.True(failure.Thrown, "the staging failure never fired, so this test proves nothing");

        Assert.Equal(ReadingStatus.Missing, _h.Outcome(late.VideoId, 7)?.Status);
        Assert.Equal(ReadingStatus.Missing, _h.Outcome(late.VideoId, 14)?.Status);
        // The skipped check left the marker pending, so the uploads check still ran and the post-uploads channel
        // check retried the channel in the same pass.
        var tracking = _h.Tracking("FIXTURE_UCA")!;
        Assert.Equal(QuotaDay.For(Start), tracking.LastUploadsCheckOn);
        Assert.Equal(1, tracking.UploadsChecksSucceeded);
        Assert.Equal(QuotaDay.For(Start), tracking.LastChannelCheckOn);
        Assert.Null(tracking.AbsentSince);
    }

    [Fact]
    public async Task Tracking_CallFailsRepeatedly_BatchSplit_BadIdIsolated()
    {
        var urgent = Video("bad", Start.AddDays(-8));
        var rest = Enumerable.Range(0, 7).Select(i => Video($"ok{i}", Start.AddDays(-1).AddMinutes(-i))).ToArray();
        var (world, _) = Tracked([urgent, .. rest]);
        var behaviour = new FixtureSourceBehaviour { FailingVideoIds = new HashSet<string> { urgent.VideoId } };
        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world, behaviour));

        await _h.RunAsync(recording);

        Assert.Equal([8, 8, 4, 4, 2, 2, 1, 1, 1, 2, 4], recording.StatsBatches.Select(b => b.Count));
        Assert.Empty(_h.Snapshots(urgent.VideoId));
        Assert.Null(_h.Video(urgent.VideoId).AbsentSince);
        Assert.All(rest, v => Assert.Single(_h.Snapshots(v.VideoId)));
    }

    [Theory]
    [MemberData(nameof(ErrorCodeData.StepEndings), MemberType = typeof(ErrorCodeData))]
    public async Task Tracking_EveryStepEnding_StopsOnlyThatBucket_NothingHalfWritten(string code)
    {
        var videos = Enumerable.Range(0, 60).Select(i => Video($"{i:D2}", Start.AddDays(-2).AddMinutes(i))).ToArray();
        Tracked(videos);
        var calls = 0;
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetVideoStats = ids => Task.FromResult(++calls == 1
                ? Result<IReadOnlyList<VideoStats>>.Success([.. ids.Select(id => new VideoStats(id,
                    videos.Single(v => v.VideoId == id).PublishedAt, 600, 100, null, null))])
                : PublicChannelErrorCodes.Failure<IReadOnlyList<VideoStats>>(code)),
        };

        var result = await _h.RunAsync(scripted);

        Assert.Equal(code, result.StatsStopCode);
        Assert.Null(result.SharedStopCode);
        Assert.Equal(2, calls);
        Assert.Equal(50, _h.All<CohortVideoSnapshot>().Count);
        var unread = _h.All<CohortVideo>().Where(v => v.LastSeenAt is null).ToList();
        Assert.Equal(10, unread.Count);
        Assert.All(unread, v => Assert.Null(v.AbsentSince));
        Assert.Equal(1, result.UploadsChecksSucceeded);
    }

    [Fact]
    public async Task Tracking_RestartBetweenPasses_NoDayRowLostOrDuplicated()
    {
        var video = Video("1", Start.AddDays(-7) - Offset);
        var (world, _) = Tracked(video);

        await _h.RunAsync(_h.Fixture(world));
        await _h.RunAsync(_h.Fixture(world), _h.Factory.CreateDbContext());
        _h.Clock.Advance(TimeSpan.FromDays(1));
        await _h.RunAsync(_h.Fixture(world));

        var row = Assert.Single(_h.All<CohortVideoOutcome>());
        Assert.Equal(7, row.Day);
        Assert.Equal(ReadingStatus.OnTime, row.Status);
        Assert.Equal(2, _h.Snapshots(video.VideoId).Count);
    }

    [Fact]
    public async Task Tracking_DayRowWrittenWithItsReading_RetentionAfterVanishLosesNothing()
    {
        var video = Video("1", Start.AddDays(-7) - Offset, views: 50_000);
        var (world, _) = Tracked(video);
        await _h.RunAsync(_h.Fixture(world));
        var ids = new HashSet<string> { video.VideoId };
        var hidden = new FixtureSourceBehaviour { StatsWithheldVideoIds = ids, DetailsWithheldVideoIds = ids };

        for (var day = 1; day <= 2; day++)
        {
            _h.Clock.Advance(TimeSpan.FromDays(1));
            await _h.RunAsync(_h.Fixture(world, hidden));
            await using var db = _h.Factory.CreateDbContext();
            await new RetentionSweeper(db, _h.Options, _h.Clock, NullLogger<RetentionSweeper>.Instance).SweepAsync(default);
        }

        Assert.Equal(VideoTrackingStatus.Vanished, _h.Video(video.VideoId).Status);
        var row = _h.Outcome(video.VideoId, 7);
        Assert.NotNull(row);
        Assert.Equal(ReadingStatus.OnTime, row.Status);
        Assert.True(row.ReachedLevel1);
        Assert.Equal(1_000, row.Level1);
    }

    [Fact]
    public async Task Tracking_FullWindowApproved_EveryVideoSettlesBothDays()
    {
        var world = SyntheticWorld.Generate(new SyntheticWorldSpec
        {
            Seed = 16, Anchor = Start, Queries = ["q"], ChannelCount = 3, UploadHorizonDays = 60, VanishedFraction = 0,
            VideoVanishedFraction = 0, HighUploadFraction = 0, UploadCount = (5, 20),
        });
        foreach (var channel in world.Channels)
        {
            _h.EnrolledChannel(world, channel.ChannelId, Start);
        }

        await _h.PassDaily(() => _h.Fixture(world), 76);

        var expected = world.Channels.SelectMany(c => c.Uploads)
            .Where(v => v.PublishedAt + v.ListedPublishSkew >= Start && v.PublishedAt + v.ListedPublishSkew < Start.AddDays(60))
            .Select(v => v.VideoId).Order(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, _h.All<CohortVideo>().Select(v => v.VideoId).Order(StringComparer.Ordinal));
        var outcomes = _h.All<CohortVideoOutcome>();
        Assert.Equal(expected.Count * 2, outcomes.Count);
        Assert.All(_h.All<CohortVideo>(), v => Assert.Equal(VideoTrackingStatus.Finished, v.Status));
        Assert.All(outcomes, o => Assert.NotEqual(ReadingStatus.Missing, o.Status));
    }
}
