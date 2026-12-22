using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The Shared-bucket confirm checks: only a details omission counts a miss, at most once per quota day and
// MinHoursBetweenMisses apart; the second counted miss vanishes the video; a failed call is never a miss; and
// an absence noticed while Shared was starved is confirmed first on the next run, keeping its first-seen date.
public class TrackingStepSharedTests
{
    private readonly TrackingTestHarness _h = new();

    private (SyntheticWorld World, CohortChannel Channel) OneChannel(params SyntheticVideo[] videos)
    {
        var world = World(Channel("A", videos));
        return (world, _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-30)));
    }

    private static FixtureSourceBehaviour Withheld(bool stats, bool details, params SyntheticVideo[] videos)
    {
        var ids = videos.Select(v => v.VideoId).ToHashSet();
        return new FixtureSourceBehaviour
        {
            StatsWithheldVideoIds = stats ? ids : new HashSet<string>(),
            DetailsWithheldVideoIds = details ? ids : new HashSet<string>(),
        };
    }

    private void SeedAbsence(string videoId, int misses, DateTimeOffset? lastMissAt, DateTimeOffset absentSince) =>
        _h.Update(db => db.CohortVideos.Single(v => v.VideoId == videoId), v =>
        {
            v.AbsentSince = absentSince;
            v.ConsecutiveMisses = misses;
            v.LastMissAt = lastMissAt;
        });

    private static List<string> MethodRuns(RecordingPublicChannelDataSource recording)
    {
        var runs = new List<string>();
        foreach (var method in recording.Log.Select(l => l[..l.IndexOf(':')]).Where(m => m != "stats"))
        {
            if (runs.Count == 0 || runs[^1] != method)
            {
                runs.Add(method);
            }
        }

        return runs;
    }

    [Fact]
    public async Task Confirm_RunsBeforeUploadsAndDetails()
    {
        var absent = Video("1", Start.AddDays(-3));
        var fresh = Video("2", Start.AddDays(-2));
        var world = World(Channel("A", absent, fresh), Channel("B"));
        var channel = _h.EnrolledChannel(world, "FIXTURE_UCA", Start.AddDays(-30));
        var other = _h.EnrolledChannel(world, "FIXTURE_UCB", Start.AddDays(-30));
        _h.TrackedVideo(channel, absent);
        SeedAbsence(absent.VideoId, 0, null, Start.AddDays(-1));
        _h.Seed(new CohortChannelTracking
        {
            CohortChannelId = other.Id, StartedAt = Start.AddDays(-30), Source = DataSource.Fixture, AbsentSince = Start.AddDays(-1),
        });
        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world, Withheld(true, false, absent)));

        await _h.RunAsync(recording);

        Assert.Equal(["details", "channels", "uploads", "details"], MethodRuns(recording));
        Assert.Equal($"details:{absent.VideoId}", recording.Log.First(l => !l.StartsWith("stats:", StringComparison.Ordinal)));
        Assert.Contains(fresh.VideoId, recording.DetailsBatches[^1]);
    }

    [Fact]
    public async Task Partial_ConfirmedOmission_IsOneMiss()
    {
        var gone = Video("1", Start.AddDays(-3));
        var (world, channel) = OneChannel(gone);
        _h.TrackedVideo(channel, gone);

        var result = await _h.RunAsync(_h.Fixture(world, Withheld(true, true, gone)));

        var video = _h.Video(gone.VideoId);
        Assert.Equal(1, video.ConsecutiveMisses);
        Assert.Equal(Start, video.LastMissAt);
        Assert.Equal(Start, video.AbsentSince);
        Assert.Equal(QuotaDay.For(Start), video.LastConfirmCheckOn);
        Assert.Equal(VideoTrackingStatus.Tracking, video.Status);
        Assert.Equal(1, result.MissesCounted);
    }

    [Fact]
    public async Task Partial_DetailsWithheldOnly_NoMiss_SetsSeen()
    {
        var video = Video("1", Start.AddDays(-3));
        var (world, channel) = OneChannel(video);
        _h.TrackedVideo(channel, video);

        await _h.RunAsync(_h.Fixture(world, Withheld(false, true, video)));

        var row = _h.Video(video.VideoId);
        Assert.Equal(0, row.ConsecutiveMisses);
        Assert.Null(row.AbsentSince);
        Assert.Equal(Start, row.LastSeenAt);
        Assert.Equal(Start, row.LastConfirmedAt);
        Assert.Empty(_h.All<CohortVideoFlags>());
    }

    [Fact]
    public async Task Partial_StatsOmittedOnly_ConfirmReturnsIt_NoMiss_SetsSeen()
    {
        var video = Video("1", Start.AddDays(-3));
        var (world, channel) = OneChannel(video);
        _h.TrackedVideo(channel, video);

        var result = await _h.RunAsync(_h.Fixture(world, Withheld(true, false, video)));

        var row = _h.Video(video.VideoId);
        Assert.Equal(1, result.Omitted);
        Assert.Equal(0, result.MissesCounted);
        Assert.Equal(0, row.ConsecutiveMisses);
        Assert.Null(row.LastMissAt);
        Assert.Null(row.AbsentSince);
        Assert.Equal(Start, row.LastSeenAt);
        Assert.Equal(1, result.ConfirmChecks);
    }

    [Fact]
    public async Task Partial_SecondMissSameQuotaDay_OverTwentyHoursLater_NotCounted()
    {
        // 00:30 then 23:00 Pacific on the same quota day: 22.5 h apart, but one day can hold only one miss.
        _h.Clock.Advance(TimeSpan.FromHours(12));
        var gone = Video("1", Start.AddDays(-3));
        var (world, channel) = OneChannel(gone);
        _h.TrackedVideo(channel, gone);
        var lastMiss = Start.AddHours(-10.5);
        SeedAbsence(gone.VideoId, 1, lastMiss, lastMiss);

        var result = await _h.RunAsync(_h.Fixture(world, Withheld(true, true, gone)));

        Assert.Equal(QuotaDay.For(lastMiss), QuotaDay.For(_h.Clock.GetUtcNow()));
        var video = _h.Video(gone.VideoId);
        Assert.Equal(1, video.ConsecutiveMisses);
        Assert.Equal(lastMiss, video.LastMissAt);
        Assert.Equal(0, result.MissesCounted);
    }

    [Theory]
    [InlineData(-2)]  // 09:00 Pacific, same quota day
    [InlineData(-19)] // 16:00 Pacific the day before, under 20 h
    public async Task Partial_MissTooSoon_NotCounted(int lastMissHours)
    {
        var gone = Video("1", Start.AddDays(-3));
        var (world, channel) = OneChannel(gone);
        _h.TrackedVideo(channel, gone);
        var lastMiss = Start.AddHours(lastMissHours);
        SeedAbsence(gone.VideoId, 1, lastMiss, lastMiss);

        var result = await _h.RunAsync(_h.Fixture(world, Withheld(true, true, gone)));

        var video = _h.Video(gone.VideoId);
        Assert.Equal(1, video.ConsecutiveMisses);
        Assert.Equal(lastMiss, video.LastMissAt);
        Assert.Equal(QuotaDay.For(Start), video.LastConfirmCheckOn);
        Assert.Equal(0, result.MissesCounted);
    }

    [Fact]
    public async Task Partial_SecondCountedMiss_Vanishes_NoOutcome()
    {
        var gone = Video("1", Start.AddDays(-3));
        var (world, channel) = OneChannel(gone);
        _h.TrackedVideo(channel, gone);
        SeedAbsence(gone.VideoId, 1, Start.AddDays(-1), Start.AddDays(-1));

        var result = await _h.RunAsync(_h.Fixture(world, Withheld(true, true, gone)));

        var video = _h.Video(gone.VideoId);
        Assert.Equal(VideoTrackingStatus.Vanished, video.Status);
        Assert.Equal(Start, video.VanishedAt);
        Assert.Equal(Start.AddDays(-1), video.AbsentSince);
        Assert.Equal(1, result.VideosVanished);
        Assert.Empty(_h.All<CohortVideoOutcome>());
    }

    [Fact]
    public async Task Partial_ElevenVanishedInTwelve_AllRecordMisses()
    {
        var gone = Enumerable.Range(0, 11).Select(i => Video($"g{i:D2}", Start.AddDays(-3)) with { VanishedAt = Start.AddHours(-1) });
        var alive = Video("alive", Start.AddDays(-3));
        var all = gone.Append(alive).ToArray();
        var (world, channel) = OneChannel(all);
        foreach (var video in all)
        {
            _h.TrackedVideo(channel, video);
        }

        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world));
        await _h.RunAsync(recording);

        Assert.Equal(12, recording.StatsBatches[0].Count);
        Assert.All(_h.All<CohortVideo>().Where(v => v.VideoId != alive.VideoId), v => Assert.Equal(1, v.ConsecutiveMisses));
        Assert.Equal(0, _h.Video(alive.VideoId).ConsecutiveMisses);
    }

    [Theory]
    [InlineData(AllOmittedBatchMode.EmptyList)]
    [InlineData(AllOmittedBatchMode.NotFound)]
    public async Task Partial_EmptyAndNotFound_BothCountAllOmitted(AllOmittedBatchMode mode)
    {
        var first = Video("1", Start.AddDays(-3)) with { VanishedAt = Start.AddHours(-1) };
        var second = Video("2", Start.AddDays(-3)) with { VanishedAt = Start.AddHours(-1) };
        var (world, channel) = OneChannel(first, second);
        _h.TrackedVideo(channel, first);
        _h.TrackedVideo(channel, second);

        var result = await _h.RunAsync(_h.Fixture(world, new FixtureSourceBehaviour { AllOmittedBatch = mode }));

        Assert.All(_h.All<CohortVideo>(), v => Assert.Equal(1, v.ConsecutiveMisses));
        Assert.Equal(2, result.MissesCounted);
        Assert.Null(result.SharedStopCode);
    }

    [Fact]
    public async Task Confirm_FailedCall_NoMiss_CheckRetriedNextRun()
    {
        var gone = Video("1", Start.AddDays(-3));
        var (world, channel) = OneChannel(gone);
        _h.TrackedVideo(channel, gone);
        SeedAbsence(gone.VideoId, 0, null, Start.AddDays(-1));

        await _h.RunAsync(_h.Fixture(world, new FixtureSourceBehaviour { FailingVideoIds = new HashSet<string> { gone.VideoId } }));

        var failed = _h.Video(gone.VideoId);
        Assert.Equal(0, failed.ConsecutiveMisses);
        Assert.Null(failed.LastConfirmCheckOn);
        Assert.Null(failed.LastMissAt);

        _h.Clock.Advance(TimeSpan.FromDays(1));
        await _h.RunAsync(_h.Fixture(world, Withheld(true, true, gone)));
        Assert.Equal(1, _h.Video(gone.VideoId).ConsecutiveMisses);
    }

    [Fact]
    public async Task Tracking_SharedStarvedAfterOmission_ConfirmRunsFirstNextRun_FactsCorrect()
    {
        var gone = Video("1", Start.AddDays(-3)) with { VanishedAt = Start.AddHours(-1) };
        var (world, channel) = OneChannel(gone);
        _h.TrackedVideo(channel, gone);

        _h.Configure(quota: new FormatPredictorQuotaOptions { SharedDailyUnits = 0 });
        await _h.RunAsync(_h.Metered(_h.Fixture(world)));
        Assert.Equal(0, _h.Video(gone.VideoId).ConsecutiveMisses);

        _h.Configure();
        _h.Clock.Advance(TimeSpan.FromDays(1));
        var recording = new RecordingPublicChannelDataSource(_h.Fixture(world));
        await _h.RunAsync(_h.Metered(recording));
        Assert.Equal($"details:{gone.VideoId}", recording.Log.First(l => !l.StartsWith("stats:", StringComparison.Ordinal)));

        _h.Clock.Advance(TimeSpan.FromDays(1));
        await _h.RunAsync(_h.Metered(_h.Fixture(world)));
        var video = _h.Video(gone.VideoId);
        Assert.Equal(VideoTrackingStatus.Vanished, video.Status);
        Assert.Equal(Start, video.AbsentSince);
        Assert.Equal(Start.AddDays(2), video.VanishedAt);
    }

    [Fact]
    public async Task Tracking_DeletionConfirmedAfterDay14Row_FactsStillShowDeletedBefore14()
    {
        var published = Start.AddDays(-13);
        var gone = Video("1", published) with { VanishedAt = published.AddDays(13.5) };
        var (world, channel) = OneChannel(gone);
        _h.TrackedVideo(channel, gone);

        for (var day = 0; day < 6; day++)
        {
            _h.Configure(quota: day is >= 1 and <= 3 ? new FormatPredictorQuotaOptions { SharedDailyUnits = 0 } : null);
            await _h.RunAsync(_h.Metered(_h.Fixture(world)));
            _h.Clock.Advance(TimeSpan.FromDays(1));
        }

        var video = _h.Video(gone.VideoId);
        var row = _h.Outcome(gone.VideoId, 14);
        Assert.NotNull(row);
        Assert.Equal(ReadingStatus.Missing, row.Status);
        Assert.Equal(VideoTrackingStatus.Vanished, video.Status);
        Assert.True(row.SettledAt < video.VanishedAt);
        Assert.NotNull(video.AbsentSince);
        Assert.True(video.AbsentSince <= row.DueAt);
    }
}
