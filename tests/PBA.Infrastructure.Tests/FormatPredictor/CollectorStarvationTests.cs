using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// When a bucket runs short, the work with the harder deadline must get it: tracking's day-14 readings before the
// sweep's re-reads. Through the production step order and the real QuotaGuard, so a wrong DI order starves the
// wrong step and fails here.
public class CollectorStarvationTests
{
    private static readonly DateTimeOffset Now = EnrolmentTestHarness.Start;
    private static readonly Guid Stratum = new("aaaaaaaa-0000-0000-0000-000000000117");

    [Fact]
    public async Task Collector_BatchStatsStarved_TrackingBeforeSweep()
    {
        var tracked = new SyntheticVideo("FIXTURE_vtracked", Now.AddDays(-14).AddHours(1), 5_000);
        var finished = new SyntheticVideo("FIXTURE_vfinished", Now.AddDays(-40), 5_000);
        var world = SyntheticWorld.FromChannels([
            new SyntheticChannel("FIXTURE_UCenrolled", "FIXTURE_UUenrolled", Now.AddDays(-400), 100, ["q"], null, [tracked, finished]),
        ]);
        await using var h = new CollectorPassHarness(world);
        h.Configure(quota: new FormatPredictorQuotaOptions { BatchGetStatsDailyCalls = 1 });
        var t = h.Options.CurrentValue.Tracking.ToThresholds();
        var channel = new CohortChannel
        {
            ChannelId = "FIXTURE_UCenrolled", StratumFormatId = Stratum, FirstFoundAt = Now.AddDays(-50),
            Status = CohortStatus.Enrolled, EnrolledAt = Now.AddDays(-49), LastConfirmedAt = Now.AddDays(-26),
            Source = DataSource.Fixture,
        };
        var metadata = new CohortChannelMetadata
        {
            CohortChannelId = channel.Id, AccountCreatedAt = Now.AddDays(-400), UploadsPlaylistId = "FIXTURE_UUenrolled",
            RefreshedAt = Now.AddDays(-26), Source = DataSource.Fixture,
        };
        var trackedRow = new CohortVideo
        {
            VideoId = tracked.VideoId, CohortChannelId = channel.Id, FirstSeenAt = tracked.PublishedAt,
            Status = VideoTrackingStatus.Tracking, Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(trackedRow, tracked.PublishedAt, t);
        var finishedRow = new CohortVideo
        {
            VideoId = finished.VideoId, CohortChannelId = channel.Id, FirstSeenAt = finished.PublishedAt,
            Status = VideoTrackingStatus.Finished, LastConfirmedAt = Now.AddDays(-26), Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(finishedRow, finished.PublishedAt, t);
        h.Seed(channel, metadata, trackedRow, finishedRow);

        Assert.Equal(CollectorPassOutcome.Ran, await h.PassAsync());

        var batch = Assert.Single(h.Recording.StatsBatches);
        Assert.Contains(tracked.VideoId, batch);
        Assert.DoesNotContain(finished.VideoId, batch);
        var today = QuotaDay.For(Now);
        Assert.Contains(h.All<CohortVideoSnapshot>(), s => s.CohortVideoId == trackedRow.Id && s.CapturedOn == today);
        // Tracking's uploads check lists the finished video and so confirms it; what the starved sweep must not
        // have done is read its stats: no snapshot and no metadata row for it.
        Assert.DoesNotContain(h.All<CohortVideoSnapshot>(), s => s.CohortVideoId == finishedRow.Id);
        Assert.DoesNotContain(h.All<CohortVideoMetadata>(), m => m.CohortVideoId == finishedRow.Id);
        Assert.Equal(Now, h.All<CohortChannel>().Single().LastConfirmedAt);
    }
}
