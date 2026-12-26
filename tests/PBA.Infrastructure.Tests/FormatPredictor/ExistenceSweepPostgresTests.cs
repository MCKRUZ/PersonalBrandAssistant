using Microsoft.Extensions.Logging.Abstractions;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Approved statistics live only while the sweep keeps re-confirming their parents. Whole collector passes on
// Postgres with retention run before each pass; when the passes stop, the day-0 statistics go on the exact day
// their parent's confirmation passes ConfirmationDays - SafetyMarginDays. Its own class (and so its own database),
// so neither retention runs nor the quota ledger bleed into the unapproved test. Requires Docker.
public class ExistenceSweepPostgresTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>
{
    private static readonly DateTimeOffset Now = EnrolmentTestHarness.Start;
    private static readonly SyntheticVideo Finished = new("FIXTURE_vpgkept", Now.AddDays(-190), 5_000);

    [Fact]
    public async Task ExistenceSweep_KeepsApprovedStatisticsAlive_StopsWhenSweepStops()
    {
        var world = SyntheticWorld.FromChannels([
            new SyntheticChannel("FIXTURE_UCpgkept", "FIXTURE_UUpgkept", Now.AddDays(-400), 100, ["q"], null, [Finished]),
        ]);
        await using var h = new CollectorPassHarness(world, new PostgresContextFactory(fixture.Options));
        var (channelId, videoId) = await SeedAsync(h);

        await h.PassAsync();
        await h.PassDailyAsync(40, _ => RetentionSweepAsync(h));

        Assert.Equal((true, true), DayZeroStatistics(h, channelId, videoId));
        Assert.Contains(h.All<CohortChannelMetadata>(), m => m.CohortChannelId == channelId);
        Assert.Contains(h.All<CohortVideoMetadata>(), m => m.CohortVideoId == videoId);
        Assert.Contains(h.All<CohortVideoFlags>(), f => f.CohortVideoId == videoId);
        Assert.Contains(h.All<CohortVideoText>(), t => t.CohortVideoId == videoId);
        var channelConfirmed = h.All<CohortChannel>().Single().LastConfirmedAt!.Value;
        var videoConfirmed = h.All<CohortVideo>().Single().LastConfirmedAt!.Value;
        Assert.True(channelConfirmed > Now && videoConfirmed > Now, "the sweep never re-confirmed");

        var retention = h.Options.CurrentValue.Retention;
        var limit = TimeSpan.FromDays(retention.ConfirmationDays - retention.SafetyMarginDays);
        var seen = new List<(bool Channel, bool Video)>();
        for (var day = 1; day <= 31; day++)
        {
            h.Clock.Advance(TimeSpan.FromDays(1));
            await RetentionSweepAsync(h);
            var now = h.Clock.GetUtcNow();
            var expected = (now - channelConfirmed <= limit, now - videoConfirmed <= limit);
            var actual = DayZeroStatistics(h, channelId, videoId);
            Assert.True(expected == actual, $"day {day} after the sweep stopped: expected {expected}, found {actual}");
            seen.Add(actual);
        }

        Assert.Contains((true, true), seen);
        Assert.Equal((false, false), seen[^1]);
        Assert.Contains(h.All<CohortVideoOutcome>(), o => o.CohortVideoId == videoId);
    }

    private static (bool Channel, bool Video) DayZeroStatistics(CollectorPassHarness h, Guid channelId, Guid videoId)
    {
        var day0 = QuotaDay.For(Now);
        return (h.All<CohortChannelSnapshot>().Any(s => s.CohortChannelId == channelId && s.CapturedOn == day0),
            h.All<CohortVideoSnapshot>().Any(s => s.CohortVideoId == videoId && s.CapturedOn == day0));
    }

    private static async Task RetentionSweepAsync(CollectorPassHarness h)
    {
        await using var db = h.Factory.CreateDbContext();
        await new RetentionSweeper(db, h.Options, h.Clock, NullLogger<RetentionSweeper>.Instance).SweepAsync(default);
    }

    // An enrolled channel long past its uploads window (so the sweep is its only checker) and a finished video,
    // every row written and confirmed on day 0.
    private static async Task<(Guid Channel, Guid Video)> SeedAsync(CollectorPassHarness h)
    {
        Guid formatId;
        await using (var db = h.Factory.CreateDbContext())
        {
            formatId = await TrackingTestRows.SeedFormatAsync(db);
        }

        var day0 = QuotaDay.For(Now);
        var channel = new CohortChannel
        {
            ChannelId = "FIXTURE_UCpgkept", StratumFormatId = formatId, FirstFoundAt = Now.AddDays(-201),
            Status = CohortStatus.Enrolled, EnrolledAt = Now.AddDays(-200), LastConfirmedAt = Now, Source = DataSource.Fixture,
        };
        var video = new CohortVideo
        {
            VideoId = Finished.VideoId, CohortChannelId = channel.Id, FirstSeenAt = Finished.PublishedAt,
            Status = VideoTrackingStatus.Finished, LastConfirmedAt = Now, Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(video, Finished.PublishedAt, h.Options.CurrentValue.Tracking.ToThresholds());
        h.Seed(channel, video, TrackingTestRows.Outcome(video.Id, 14),
            new CohortChannelMetadata
            {
                CohortChannelId = channel.Id, AccountCreatedAt = Now.AddDays(-400), UploadsPlaylistId = "FIXTURE_UUpgkept",
                RefreshedAt = Now, Source = DataSource.Fixture,
            },
            new CohortChannelSnapshot
            {
                CohortChannelId = channel.Id, CapturedOn = day0, Subscribers = 100, VideoCount = 1, CapturedAt = Now,
                Source = DataSource.Fixture,
            },
            new CohortVideoMetadata
            {
                CohortVideoId = video.Id, PublishedAt = Finished.PublishedAt, DurationSeconds = 600, RefreshedAt = Now,
                Source = DataSource.Fixture,
            },
            new CohortVideoFlags { CohortVideoId = video.Id, CategoryId = "27", RefreshedAt = Now, Source = DataSource.Fixture },
            new CohortVideoText { CohortVideoId = video.Id, Title = "A title", RefreshedAt = Now, Source = DataSource.Fixture },
            new CohortVideoSnapshot { CohortVideoId = video.Id, CapturedOn = day0, Views = 10, CapturedAt = Now, Source = DataSource.Fixture });
        return (channel.Id, video.Id);
    }
}

// Unapproved, a channel's whole tree goes 29 days after FirstFoundAt, however hard tracking and the sweep work on
// it. Daily collector passes from discovery on Postgres, retention before each pass; the census is taken right
// after each retention run, before the pass that could rediscover the channel. Requires Docker.
public class TrackingUnapprovedPostgresTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>
{
    private static readonly DateTimeOffset Now = EnrolmentTestHarness.Start;
    private const string ChannelId = "FIXTURE_UCpgunap";

    [Fact]
    public async Task Tracking_Unapproved_CohortDeletedOnTime()
    {
        await using var h = new CollectorPassHarness(World(), new PostgresContextFactory(fixture.Options));
        // Recheck at 10 days, so the sweep's refresh falls well inside the 29 days.
        h.Configure(tracking: new FormatPredictorTrackingOptions { ExistenceRecheckDays = 10 }, approved: false);
        h.Seed(new FormatDefinition
        {
            Key = "pgunap", Name = "pgunap", Description = "pgunap", IsActive = true, CreatedAt = Now, SearchQueries = ["pgq"],
        });
        var census = new List<(TimeSpan Age, Census Rows)>();

        await h.PassAsync();
        var channel = h.All<CohortChannel>().Single();
        Assert.Equal((ChannelId, CohortStatus.Enrolled), (channel.ChannelId, channel.Status));
        await h.PassDailyAsync(31, async _ =>
        {
            await RetentionSweepAsync(h);
            census.Add((h.Clock.GetUtcNow() - channel.FirstFoundAt, Take(h, channel.EnrolledAt!.Value)));
        });

        var retention = h.Options.CurrentValue.Retention;
        var limit = TimeSpan.FromDays(retention.UnapprovedDays - retention.SafetyMarginDays);
        var lastKept = census.Last(c => c.Age <= limit).Rows;
        var firstGone = census.First(c => c.Age > limit).Rows;
        Assert.True(lastKept is { Channels: 1, Videos: > 0, VideoSnapshots: > 0, ChannelSnapshots: > 0, Outcomes: > 0 }, lastKept.ToString());
        Assert.True(lastKept.SweptAfterEnrolment, lastKept.ToString());
        Assert.Equal(new Census(0, 0, 0, 0, 0, false), firstGone);
    }

    // Four uploads before discovery (enough to enrol) and two after it, for tracking to register and read.
    private static SyntheticWorld World() => SyntheticWorld.FromChannels([
        new SyntheticChannel(ChannelId, "FIXTURE_UUpgunap", Now.AddDays(-40), 100, ["pgq"], null,
        [
            .. Enumerable.Range(0, 4).Select(i => new SyntheticVideo($"FIXTURE_vpgold{i}", Now.AddDays(-10 + i), 5_000)),
            new SyntheticVideo("FIXTURE_vpgnew1", Now.AddDays(2), 5_000),
            new SyntheticVideo("FIXTURE_vpgnew2", Now.AddDays(4), 5_000),
        ]),
    ]);

    // SweptAfterEnrolment: the channel's metadata was refreshed after enrolment and a second channels.list request
    // for it was recorded (the first is enrolment's; tracking asks only for channels with an absence marker).
    private sealed record Census(int Channels, int Videos, int VideoSnapshots, int ChannelSnapshots, int Outcomes,
        bool SweptAfterEnrolment);

    private static Census Take(CollectorPassHarness h, DateTimeOffset enrolledAt) => new(
        h.All<CohortChannel>().Count(c => c.ChannelId == ChannelId),
        h.All<CohortVideo>().Count,
        h.All<CohortVideoSnapshot>().Count,
        h.All<CohortChannelSnapshot>().Count,
        h.All<CohortVideoOutcome>().Count,
        h.All<CohortChannelMetadata>().Any(m => m.RefreshedAt > enrolledAt)
            && h.Recording.ChannelBatches.Count(b => b.Contains(ChannelId)) >= 2);

    private static async Task RetentionSweepAsync(CollectorPassHarness h)
    {
        await using var db = h.Factory.CreateDbContext();
        await new RetentionSweeper(db, h.Options, h.Clock, NullLogger<RetentionSweeper>.Instance).SweepAsync(default);
    }
}
