using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

// The tracking block is how the owner sees slice 3 working between reviews: how many readings landed on time,
// what is waiting on a confirm check, and whether the existence sweep is keeping up with the retention clocks.
// A count that drifts from the rule it reports on would hide exactly the failure it exists to show.
public class GetFormatPredictorStatusTrackingTests
{
    private static readonly DateTimeOffset Edge = Now.AddDays(-25);
    private static readonly DateTimeOffset Older = Edge.AddMinutes(-1);
    private static readonly DateTimeOffset Fresh = Now.AddDays(-1);
    private static int _videoNumber;

    private static CohortChannel Enrolled(ApplicationDbContext db, Guid stratum, DateTimeOffset? confirmed = null,
        DateTimeOffset? metadataAt = null, DataSource source = DataSource.Fixture)
    {
        var channel = Channel(stratum, CohortStatus.Enrolled, source);
        channel.LastConfirmedAt = confirmed ?? Fresh;
        db.CohortChannels.Add(channel);
        db.CohortChannelMetadata.Add(new CohortChannelMetadata
        {
            CohortChannelId = channel.Id, UploadsPlaylistId = "UU" + channel.ChannelId, RefreshedAt = metadataAt ?? Fresh,
            Source = source,
        });
        return channel;
    }

    private static CohortVideo Video(ApplicationDbContext db, CohortChannel channel,
        VideoTrackingStatus status = VideoTrackingStatus.Finished, DateTimeOffset? firstSeenAt = null)
    {
        var video = new CohortVideo
        {
            VideoId = "FIXTURE_v" + Interlocked.Increment(ref _videoNumber), CohortChannelId = channel.Id,
            FirstSeenAt = firstSeenAt ?? Now.AddDays(-3), Status = status, LastConfirmedAt = Fresh, Source = channel.Source,
        };
        db.CohortVideos.Add(video);
        return video;
    }

    /// <summary>Gives the video fresh metadata, flags and text unless a clock is given; null skips that row.</summary>
    private static void Rows(ApplicationDbContext db, CohortVideo v, DateTimeOffset? metadataAt = default,
        DateTimeOffset? flagsAt = default, DateTimeOffset? textAt = default, bool skipMetadata = false)
    {
        if (!skipMetadata)
        {
            db.CohortVideoMetadata.Add(new CohortVideoMetadata
                { CohortVideoId = v.Id, PublishedAt = v.FirstSeenAt, DurationSeconds = 600, RefreshedAt = metadataAt ?? Fresh, Source = v.Source });
        }

        db.CohortVideoFlags.Add(new CohortVideoFlags { CohortVideoId = v.Id, CategoryId = "1", RefreshedAt = flagsAt ?? Fresh, Source = v.Source });
        db.CohortVideoText.Add(new CohortVideoText { CohortVideoId = v.Id, Title = "t", RefreshedAt = textAt ?? Fresh, Source = v.Source });
    }

    private static CohortChannelTracking Tracking(ApplicationDbContext db, CohortChannel channel, int succeeded, int failed,
        DateTimeOffset? windowClosedAt = null)
    {
        var tracking = new CohortChannelTracking
        {
            CohortChannelId = channel.Id, StartedAt = Now.AddDays(-10), Source = channel.Source,
            UploadsChecksSucceeded = succeeded, UploadsChecksFailed = failed, WindowClosedAt = windowClosedAt,
        };
        db.CohortChannelTracking.Add(tracking);
        return tracking;
    }

    private static CohortVideoOutcome Outcome(CohortVideo v, int day, ReadingStatus status) => new()
    {
        CohortVideoId = v.Id, Day = day, Status = status, SettledAt = Now, DueAt = Now, Source = v.Source,
    };

    private static async Task<TrackingStatusDto> TrackingAsync(ApplicationDbContext db) =>
        (await RunAsync(db, Settings(), Healthy())).Tracking;

    [Fact]
    public async Task Handle_TrackingVideoCounts_ByStatusAndReappeared()
    {
        await using var db = CreateContext();
        var channel = Enrolled(db, Guid.NewGuid());
        foreach (var status in Enumerable.Repeat(VideoTrackingStatus.Tracking, 3)
            .Concat(Enumerable.Repeat(VideoTrackingStatus.Finished, 2)).Concat(Enumerable.Repeat(VideoTrackingStatus.Vanished, 4)))
        {
            Video(db, channel, status);
        }

        db.CohortVideos.Local.First(v => v.Status == VideoTrackingStatus.Vanished).ReappearedAt = Now.AddDays(-1);
        await db.SaveChangesAsync();

        var tracking = await TrackingAsync(db);

        Assert.Equal(new TrackedVideosDto(3, 2, 4, 1), tracking.Videos);
    }

    [Fact]
    public async Task Handle_OutcomeCounts_AllSixRowsEvenWhenZero()
    {
        await using var db = CreateContext();
        Assert.Equal(
            [new(7, ReadingStatus.OnTime, 0), new(7, ReadingStatus.Late, 0), new(7, ReadingStatus.Missing, 0),
                new(14, ReadingStatus.OnTime, 0), new(14, ReadingStatus.Late, 0), new(14, ReadingStatus.Missing, 0)],
            (await TrackingAsync(db)).Outcomes);

        var channel = Enrolled(db, Guid.NewGuid());
        var (a, b) = (Video(db, channel), Video(db, channel));
        db.CohortVideoOutcomes.AddRange(Outcome(a, 7, ReadingStatus.OnTime), Outcome(b, 7, ReadingStatus.OnTime),
            Outcome(a, 14, ReadingStatus.Late));
        await db.SaveChangesAsync();

        OutcomeCountDto[] expected =
        [
            new(7, ReadingStatus.OnTime, 2), new(7, ReadingStatus.Late, 0), new(7, ReadingStatus.Missing, 0),
            new(14, ReadingStatus.OnTime, 0), new(14, ReadingStatus.Late, 1), new(14, ReadingStatus.Missing, 0),
        ];
        Assert.Equal(expected, (await TrackingAsync(db)).Outcomes);
    }

    [Fact]
    public async Task Handle_PendingConfirm_ExcludesCheckedTodayAndVanished()
    {
        await using var db = CreateContext();
        var channel = Enrolled(db, Guid.NewGuid());
        DateOnly?[] checkedOn = [null, Today.AddDays(-1), Today];
        foreach (var day in checkedOn)
        {
            var v = Video(db, channel);
            v.AbsentSince = Now.AddDays(-2);
            v.LastConfirmCheckOn = day;
        }

        Video(db, channel, VideoTrackingStatus.Vanished).AbsentSince = Now.AddDays(-2);
        Video(db, channel);
        await db.SaveChangesAsync();

        Assert.Equal(2, (await TrackingAsync(db)).PendingConfirmChecks);
    }

    [Fact]
    public async Task Handle_ExistsButNoStats_CountsSeenWithoutMetadata()
    {
        await using var db = CreateContext();
        var channel = Enrolled(db, Guid.NewGuid());
        var yesterday = TodayStartedAt.AddHours(-1);
        Rows(db, Video(db, channel, firstSeenAt: yesterday), skipMetadata: true);
        Rows(db, Video(db, channel, firstSeenAt: yesterday));
        Rows(db, Video(db, channel, firstSeenAt: TodayStartedAt.AddHours(1)), skipMetadata: true);
        Video(db, channel, firstSeenAt: yesterday).LastConfirmedAt = null;
        Video(db, channel, VideoTrackingStatus.Vanished, yesterday);
        await db.SaveChangesAsync();

        Assert.Equal(1, (await TrackingAsync(db)).ExistsButNoStats);
    }

    [Fact]
    public async Task Handle_PoorCoverage_StrictlyMoreThanHalfFailed()
    {
        await using var db = CreateContext();
        var stratum = Guid.NewGuid();
        Tracking(db, Enrolled(db, stratum), 2, 2);
        Tracking(db, Enrolled(db, stratum), 2, 3);
        Tracking(db, Enrolled(db, stratum), 0, 1);
        Tracking(db, Enrolled(db, stratum), 0, 0);
        await db.SaveChangesAsync();

        Assert.Equal(2, (await TrackingAsync(db)).PoorCoverageChannels);
    }

    [Fact]
    public async Task Handle_PublishTimeMismatchAndWindowCounts()
    {
        await using var db = CreateContext();
        var stratum = Guid.NewGuid();
        var channel = Enrolled(db, stratum);
        Video(db, channel).PublishTimeMismatch = true;
        Video(db, channel).PublishTimeMismatch = true;
        Video(db, channel);
        Tracking(db, channel, 1, 0);
        Tracking(db, Enrolled(db, stratum), 1, 0);
        Tracking(db, Enrolled(db, stratum), 1, 0, Now.AddDays(-1));
        await db.SaveChangesAsync();

        var tracking = await TrackingAsync(db);

        Assert.Equal((2, 2, 1), (tracking.PublishTimeMismatches, tracking.ChannelTrackingOpen, tracking.ChannelTrackingClosed));
    }

    [Fact]
    public async Task Handle_ExistenceBacklog_PerRowType_StrictCutoff_IgnoresCandidatesAndVanished()
    {
        await using var db = CreateContext();
        var stratum = Guid.NewGuid();
        var channel = Enrolled(db, stratum);
        foreach (var clock in new[] { Edge, Older })
        {
            var confirmed = Video(db, channel);
            confirmed.LastConfirmedAt = clock;
            Rows(db, confirmed);
            Rows(db, Video(db, channel), metadataAt: clock);
            Rows(db, Video(db, channel), flagsAt: clock);
            Rows(db, Video(db, channel), textAt: clock);
            Enrolled(db, stratum, confirmed: clock);
            Enrolled(db, stratum, metadataAt: clock);
        }

        var candidate = Channel(stratum, CohortStatus.Candidate);
        db.CohortChannels.Add(candidate);
        var vanished = Video(db, channel, VideoTrackingStatus.Vanished);
        vanished.LastConfirmedAt = Older;
        Rows(db, vanished, Older, Older, Older);
        var stuck = Video(db, channel, VideoTrackingStatus.Tracking);
        stuck.LastConfirmedAt = Older;
        Rows(db, stuck);
        await db.SaveChangesAsync();

        var backlog = (await TrackingAsync(db)).ExistenceBacklog;

        Assert.Equal(new ExistenceBacklogDto(VideoConfirmation: 2, VideoMetadata: 1, VideoFlags: 1, VideoText: 1,
            ChannelConfirmation: 1, ChannelMetadata: 1), backlog);
    }

    [Fact]
    public async Task Handle_TrackingCounts_OtherSourceIgnored()
    {
        await using var db = CreateContext();
        SeedEveryCount(db, DataSource.Fixture);
        await db.SaveChangesAsync();
        var before = await TrackingAsync(db);

        SeedEveryCount(db, DataSource.YouTubeApi);
        await db.SaveChangesAsync();
        var after = await TrackingAsync(db);

        Assert.Equal(new TrackedVideosDto(0, 2, 0, 1), before.Videos);
        Assert.Equal((1, 1, 1, 1, 1), (before.PendingConfirmChecks, before.ExistsButNoStats, before.PoorCoverageChannels,
            before.PublishTimeMismatches, before.ChannelTrackingOpen));
        Assert.Equal(new ExistenceBacklogDto(1, 1, 1, 1, 1, 1), before.ExistenceBacklog);
        Assert.Equal(1, before.Outcomes.Single(o => o.Day == 14 && o.Status == ReadingStatus.OnTime).Count);
        Assert.Equal(before.Outcomes, after.Outcomes);
        Assert.Equal(before with { Outcomes = NoOutcomes }, after with { Outcomes = NoOutcomes });
    }

    private static readonly OutcomeCountDto[] NoOutcomes = [];

    /// <summary>One finished video and one channel that each move every count of the block by one.</summary>
    private static void SeedEveryCount(ApplicationDbContext db, DataSource source)
    {
        var channel = Enrolled(db, Guid.NewGuid(), Older, Older, source);
        Tracking(db, channel, 0, 1);
        var stale = Video(db, channel, firstSeenAt: Now.AddDays(-40));
        stale.LastConfirmedAt = Older;
        stale.PublishTimeMismatch = true;
        stale.AbsentSince = Now.AddDays(-1);
        stale.ReappearedAt = Now.AddDays(-5);
        Rows(db, stale, metadataAt: Older, flagsAt: Older, textAt: Fresh);
        db.CohortVideoOutcomes.Add(Outcome(stale, 14, ReadingStatus.OnTime));
        Rows(db, Video(db, channel, firstSeenAt: Now.AddDays(-2)), skipMetadata: true, textAt: Older);
    }
}
