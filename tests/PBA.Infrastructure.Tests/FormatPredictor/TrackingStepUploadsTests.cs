using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The Shared-bucket channel work: uploads checks register only in-window videos and count coverage honestly
// (a not-found playlist on a live channel is a successful check that found nothing); a channel vanish is all
// or nothing; the window closes on time; and missing details are fetched only for live videos.
public class TrackingStepUploadsTests
{
    private readonly TrackingTestHarness _h = new();

    private sealed class ThrowWhenChannelChanged : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<CohortChannel>().Any(e => e.State == EntityState.Modified)
                ? throw new InvalidOperationException("simulated channel vanish save failure")
                : ValueTask.FromResult(result);
    }

    private sealed class RecordChannelSaves : SaveChangesInterceptor
    {
        public List<int> VideosPerChannelSave { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            if (tracker.Entries<CohortChannel>().Any(e => e.State == EntityState.Modified))
            {
                VideosPerChannelSave.Add(tracker.Entries<CohortVideo>().Count(e => e.State == EntityState.Modified));
            }

            return ValueTask.FromResult(result);
        }
    }

    // A channel already gone from the world, with two finished videos whose result rows are already written.
    private (SyntheticWorld World, CohortChannel Channel) VanishedChannelWithFinishedVideos()
    {
        var videos = new[] { Video("1", Start.AddDays(-30)), Video("2", Start.AddDays(-29)) };
        var world = World(Channel("A", videos) with { VanishedAt = Start.AddHours(-2) });
        var channel = _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-40));
        foreach (var video in videos)
        {
            var row = _h.TrackedVideo(channel, video);
            _h.Update(db => db.CohortVideos.Single(v => v.Id == row.Id), v => v.Status = VideoTrackingStatus.Finished);
            _h.Seed(TrackingTestRows.Outcome(row.Id, 7, ReadingStatus.Missing), TrackingTestRows.Outcome(row.Id, 14, ReadingStatus.Missing));
        }

        return (world, channel);
    }

    // A refusal or an outage is never a miss. Only codes that never asked YouTube about the channel count nothing.
    [Theory]
    [MemberData(nameof(ErrorCodeData.StepEndings), MemberType = typeof(ErrorCodeData))]
    public async Task Tracking_UploadsStepEnding_StopsShared_NeverAMiss(string code)
    {
        var world = World(Channel("A"), Channel("B"));
        _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-10));
        _h.EnrolledChannel(world, "FIXTURE_UCB", Start.AddDays(-10));
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetUploads = (_, _) => Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(code)),
        };

        var result = await _h.RunAsync(scripted);

        var countsNothing = code is PublicChannelErrorCodes.NotApproved or PublicChannelErrorCodes.Misconfigured;
        Assert.Equal(code, result.SharedStopCode);
        Assert.Equal(1, scripted.UploadsCalls);
        Assert.Equal(0, scripted.ChannelsCalls);
        Assert.Equal(countsNothing ? 0 : 1, result.UploadsChecksFailed);
        Assert.All(new[] { "FIXTURE_UCA", "FIXTURE_UCB" }, id => Assert.Null(_h.Tracking(id)?.AbsentSince));
    }

    [Fact]
    public async Task Tracking_UploadsNotFound_NoCoverageFailure_ChannelCheckQueued()
    {
        var world = World(Channel("A"));
        _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-10));
        var scripted = new ScriptedPublicChannelDataSource
        {
            OnGetUploads = (_, _) => Task.FromResult(PublicChannelErrorCodes.Failure<UploadsPage>(PublicChannelErrorCodes.NotFound)),
            OnGetChannels = ids => Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success(
                [new ChannelFacts("FIXTURE_UCA", Start.AddDays(-400), 100, 0, "FIXTURE_UUA")])),
        };

        var result = await _h.RunAsync(scripted);

        var tracking = _h.Tracking("FIXTURE_UCA");
        Assert.NotNull(tracking);
        Assert.Equal(1, tracking.UploadsChecksSucceeded);
        Assert.Equal(0, tracking.UploadsChecksFailed);
        Assert.Null(tracking.AbsentSince);
        Assert.Equal(Start, tracking.LastSuccessfulCheckAt);
        Assert.Equal(QuotaDay.For(Start), tracking.LastChannelCheckOn);
        Assert.Equal(1, scripted.ChannelsCalls);
        Assert.Equal(1, result.UploadsChecksSucceeded);
        Assert.Equal(Start, _h.ChannelRow("FIXTURE_UCA").LastConfirmedAt);
    }

    [Fact]
    public async Task Tracking_UploadsNotFound_ChannelOmittedTwice_ChannelAndVideosVanishedInOneSave()
    {
        var (world, _) = VanishedChannelWithFinishedVideos();
        await _h.RunAsync(_h.Fixture(world));
        Assert.Equal(1, _h.Tracking("FIXTURE_UCA")!.ConsecutiveMisses);
        Assert.Equal(Start, _h.Tracking("FIXTURE_UCA")!.AbsentSince);

        _h.Clock.Advance(TimeSpan.FromDays(1));
        var saves = new RecordChannelSaves();
        var result = await _h.RunAsync(_h.Fixture(world), saves);

        Assert.Equal([2], saves.VideosPerChannelSave);
        Assert.Equal(1, result.ChannelsVanished);
        Assert.Equal(CohortStatus.Vanished, _h.ChannelRow("FIXTURE_UCA").Status);
        Assert.All(_h.All<CohortVideo>(), v =>
        {
            Assert.Equal(VideoTrackingStatus.Vanished, v.Status);
            Assert.Equal(Start.AddDays(1), v.VanishedAt);
            Assert.Equal(Start, v.AbsentSince);
        });
        Assert.Equal(4, _h.All<CohortVideoOutcome>().Count);
        Assert.Equal(0, _h.Tracking("FIXTURE_UCA")!.UploadsChecksFailed);
    }

    [Fact]
    public async Task Tracking_ChannelVanishSaveFails_NothingApplied_RetriedNextRun()
    {
        var (world, _) = VanishedChannelWithFinishedVideos();
        await _h.RunAsync(_h.Fixture(world));

        _h.Clock.Advance(TimeSpan.FromDays(1));
        await _h.RunAsync(_h.Fixture(world), new ThrowWhenChannelChanged());

        var tracking = _h.Tracking("FIXTURE_UCA")!;
        Assert.Equal(CohortStatus.Enrolled, _h.ChannelRow("FIXTURE_UCA").Status);
        Assert.Equal(1, tracking.ConsecutiveMisses);
        Assert.Equal(QuotaDay.For(Start), tracking.LastChannelCheckOn);
        Assert.All(_h.All<CohortVideo>(), v => Assert.Equal(VideoTrackingStatus.Finished, v.Status));

        _h.Clock.Advance(TimeSpan.FromDays(1));
        await _h.RunAsync(_h.Fixture(world));
        Assert.Equal(CohortStatus.Vanished, _h.ChannelRow("FIXTURE_UCA").Status);
        Assert.All(_h.All<CohortVideo>(), v => Assert.Equal(VideoTrackingStatus.Vanished, v.Status));
    }

    [Fact]
    public async Task Tracking_VanishedVideoSeenAgain_RecordsReappearance_NotRevived()
    {
        var hidden = Video("1", Start.AddDays(-3));
        var world = World(Channel("A", hidden));
        var channel = _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-30));
        _h.TrackedVideo(channel, hidden);
        var ids = new HashSet<string> { hidden.VideoId };
        var behaviour = new FixtureSourceBehaviour { StatsWithheldVideoIds = ids, DetailsWithheldVideoIds = ids };

        await _h.PassDaily(() => _h.Fixture(world, behaviour), 3);

        var video = Assert.Single(_h.All<CohortVideo>());
        Assert.Equal(VideoTrackingStatus.Vanished, video.Status);
        Assert.Equal(Start.AddDays(1), video.VanishedAt);
        Assert.Equal(Start.AddDays(1), video.ReappearedAt);
    }

    [Fact]
    public async Task Uploads_RegistersOnlyInWindowVideos()
    {
        var enrolledAt = Start.AddDays(-61);
        var before = Video("before", enrolledAt.AddHours(-1));
        var atStart = Video("at", enrolledAt);
        var last = Video("last", enrolledAt.AddDays(59));
        var after = Video("after", enrolledAt.AddDays(60));
        var world = World(Channel("A", before, atStart, last, after));
        _h.EnrolledChannel(world, "FIXTURE_UCA", enrolledAt);

        var result = await _h.RunAsync(_h.Fixture(world));

        Assert.Equal(
            new[] { atStart.VideoId, last.VideoId }.Order(StringComparer.Ordinal),
            _h.All<CohortVideo>().Select(v => v.VideoId).Order(StringComparer.Ordinal));
        Assert.Equal(2, result.VideosRegistered);
        Assert.All(_h.All<CohortVideo>(), v => Assert.Equal(Start, v.FirstSeenAt));
        Assert.Equal(atStart.PublishedAt.AddDays(16), _h.Video(atStart.VideoId).SettleBy);
    }

    [Fact]
    public async Task Uploads_FoundAfterDeadlines_SettledMissingSameRun()
    {
        var late = Video("late", Start.AddDays(-29));
        var world = World(Channel("A", late));
        _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-30));

        await _h.RunAsync(_h.Fixture(world));

        Assert.Equal(ReadingStatus.Missing, _h.Outcome(late.VideoId, 7)?.Status);
        Assert.Equal(ReadingStatus.Missing, _h.Outcome(late.VideoId, 14)?.Status);
        Assert.Equal(VideoTrackingStatus.Finished, _h.Video(late.VideoId).Status);
    }

    [Fact]
    public async Task Uploads_WindowEnds_ClosedNoMoreChecks()
    {
        // Enrolled 61 days before Start: the Start pass is window day 62 (open), the next is day 63 (closed).
        var world = World(Channel("A", Video("1", Start.AddDays(-50))));
        _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-61));
        var first = new RecordingPublicChannelDataSource(_h.Fixture(world));
        await _h.RunAsync(first);
        Assert.Single(first.UploadPlaylists);
        Assert.Null(_h.Tracking("FIXTURE_UCA")!.WindowClosedAt);

        _h.Clock.Advance(TimeSpan.FromDays(1));
        var second = new RecordingPublicChannelDataSource(_h.Fixture(world));
        await _h.RunAsync(second);

        Assert.Empty(second.UploadPlaylists);
        Assert.Equal(Start.AddDays(1), _h.Tracking("FIXTURE_UCA")!.WindowClosedAt);
    }

    [Fact]
    public async Task Uploads_NoChannelMetadata_SkippedNotCounted()
    {
        var world = World(Channel("A", Video("1", Start.AddDays(-2))));
        var channel = _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-10));
        await using (var db = _h.Factory.CreateDbContext())
        {
            db.CohortChannelMetadata.Remove(await db.CohortChannelMetadata.SingleAsync(m => m.CohortChannelId == channel.Id));
            await db.SaveChangesAsync();
        }

        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world));
        var result = await _h.RunAsync(recording);

        Assert.Empty(recording.UploadPlaylists);
        Assert.Equal(0, result.UploadsChecksSucceeded);
        Assert.Equal(0, result.UploadsChecksFailed);
        Assert.Null(_h.Tracking("FIXTURE_UCA"));
        Assert.Empty(_h.All<CohortVideo>());
    }

    [Fact]
    public async Task Details_MissingFlags_FetchedForNonVanishedOnly()
    {
        var live = Video("live", Start.AddDays(-5));
        var vanished = Video("vanished", Start.AddDays(-5));
        var otherChannels = Video("other", Start.AddDays(-5));
        var world = World(Channel("A", live, vanished), Channel("B", otherChannels));
        var a = _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-30));
        var b = _h.EnrolledChannel(world, "FIXTURE_UCB", Start.AddDays(-30));
        _h.TrackedVideo(a, live);
        var gone = _h.TrackedVideo(a, vanished);
        _h.TrackedVideo(b, otherChannels);
        _h.Update(db => db.CohortVideos.Single(v => v.Id == gone.Id), v => v.Status = VideoTrackingStatus.Vanished);
        _h.Update(db => db.CohortChannels.Single(c => c.Id == b.Id), c => c.Status = CohortStatus.Vanished);
        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world));

        var result = await _h.RunAsync(recording);

        Assert.Equal([live.VideoId], recording.DetailsBatches.SelectMany(d => d));
        Assert.Equal(1, result.DetailsWritten);
        var flags = Assert.Single(_h.All<CohortVideoFlags>());
        Assert.Equal(_h.Video(live.VideoId).Id, flags.CohortVideoId);
        Assert.Equal(live.Title, Assert.Single(_h.All<CohortVideoText>()).Title);
    }

    [Fact]
    public async Task Details_ReturnedVideoWithPendingMiss_IsAlive_AbsenceAndMissesCleared()
    {
        // Already confirm-checked today (one miss counted), finished so no stats read: only the details fetch sees it.
        var absent = Video("absent", Start.AddDays(-25));
        var world = World(Channel("A", absent));
        var channel = _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-30));
        var row = _h.TrackedVideo(channel, absent);
        _h.Update(db => db.CohortVideos.Single(v => v.Id == row.Id), v =>
        {
            v.Status = VideoTrackingStatus.Finished;
            v.AbsentSince = Start.AddHours(-2);
            v.ConsecutiveMisses = 1;
            v.LastMissAt = Start.AddHours(-2);
            v.LastConfirmCheckOn = QuotaDay.For(Start);
        });

        var result = await _h.RunAsync(_h.Fixture(world));

        var video = _h.Video(absent.VideoId);
        Assert.Equal(1, result.DetailsWritten);
        Assert.Null(video.AbsentSince);
        Assert.Equal(0, video.ConsecutiveMisses);
        Assert.Equal(Start, video.LastSeenAt);
        Assert.Equal(Start.AddHours(-2), video.LastMissAt);
    }
}
