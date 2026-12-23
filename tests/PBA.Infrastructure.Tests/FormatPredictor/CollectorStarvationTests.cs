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
        // Fresh flags and text, so neither tracking's missing-details fetch nor the sweep's videos.list picks the
        // finished video: without them tracking's details call confirmed it (observed: details batch
        // [vfinished, vtracked] ran after the uploads check and before the sweep's channels.list).
        var flags = new CohortVideoFlags
        {
            CohortVideoId = finishedRow.Id, MadeForKids = false, CategoryId = "27", RefreshedAt = Now.AddDays(-1),
            Source = DataSource.Fixture,
        };
        var text = new CohortVideoText
        {
            CohortVideoId = finishedRow.Id, Title = "A title", RefreshedAt = Now.AddDays(-1), Source = DataSource.Fixture,
        };
        h.Seed(channel, metadata, trackedRow, finishedRow, flags, text);

        Assert.Equal(CollectorPassOutcome.Ran, await h.PassAsync());

        var batch = Assert.Single(h.Recording.StatsBatches);
        Assert.Contains(tracked.VideoId, batch);
        Assert.DoesNotContain(finished.VideoId, batch);
        var today = QuotaDay.For(Now);
        Assert.Contains(h.All<CohortVideoSnapshot>(), s => s.CohortVideoId == trackedRow.Id && s.CapturedOn == today);
        // The starved sweep could reach the finished video only through batchGetStats, which the meter refused.
        Assert.DoesNotContain(h.Recording.DetailsBatches, b => b.Contains(finished.VideoId));
        Assert.Equal(Now.AddDays(-26), h.All<CohortVideo>().Single(v => v.Id == finishedRow.Id).LastConfirmedAt);
        Assert.DoesNotContain(h.All<CohortVideoSnapshot>(), s => s.CohortVideoId == finishedRow.Id);
        Assert.Equal(Now, h.All<CohortChannel>().Single().LastConfirmedAt);
    }

    [Fact]
    public async Task Collector_SharedStarved_UploadsAndSweepBeforeEnrolment()
    {
        var units = await MeasureSharedUnitsAsync();
        await using var h = new CollectorPassHarness(SharedWorld());
        h.Configure(quota: new FormatPredictorQuotaOptions { SharedDailyUnits = units });
        var (staleId, finishedId) = SeedShared(h, withCandidates: true);

        Assert.Equal(CollectorPassOutcome.Ran, await h.PassAsync());

        var tracking = h.All<CohortChannelTracking>();
        Assert.Equal(2, tracking.Count);
        Assert.All(tracking, t => Assert.Equal(1, t.UploadsChecksSucceeded));
        // Only the sweep can have asked for the stale channel: tracking's channel check needs an absence marker
        // (none is set) and enrolment's batches carry candidate IDs.
        Assert.All(tracking, t => Assert.Null(t.AbsentSince));
        Assert.Equal(new[] { "FIXTURE_UCstale" }, Assert.Single(h.Recording.ChannelBatches));
        Assert.Equal(Now, h.All<CohortChannelMetadata>().Single(m => m.CohortChannelId == staleId).RefreshedAt);
        Assert.Equal(Now, h.All<CohortChannel>().Single(c => c.Id == staleId).LastConfirmedAt);
        Assert.Equal(Now, h.All<CohortVideoFlags>().Single(f => f.CohortVideoId == finishedId).RefreshedAt);
        var candidates = h.All<CohortChannel>().Where(c => c.Status != CohortStatus.Enrolled).ToList();
        Assert.Equal(CandidateIds, candidates.Select(c => c.ChannelId).Order(StringComparer.Ordinal));
        Assert.All(candidates, c => Assert.Equal((CohortStatus.Candidate, 0), (c.Status, c.EvaluationCount)));
        Assert.Equal(units, SharedLedger(h).Sum(e => e.Units));
    }

    private static readonly string[] CandidateIds = ["FIXTURE_UCcand1", "FIXTURE_UCcand2", "FIXTURE_UCcand3"];

    // The same world and enrolled rows with no candidates and the default ceiling: what tracking and the sweep
    // spend from Shared on their own. Every Shared method costs 1 unit (MeteredPublicChannelDataSource), so the
    // ledger total must equal the count of recorded Shared calls; a cost change breaks this guard.
    private static async Task<int> MeasureSharedUnitsAsync()
    {
        await using var h = new CollectorPassHarness(SharedWorld());
        SeedShared(h, withCandidates: false);

        Assert.Equal(CollectorPassOutcome.Ran, await h.PassAsync());

        var log = h.Recording.Log;
        Assert.DoesNotContain(log, e => e.StartsWith("search:", StringComparison.Ordinal));
        var shared = SharedLedger(h);
        Assert.Equal(2, shared.Count(e => e.Method == "playlistItems.list")); // both uploads checks
        Assert.Equal(1, shared.Count(e => e.Method == "channels.list")); // the sweep, stale channel
        Assert.Equal(1, shared.Count(e => e.Method == "videos.list")); // the sweep, stale flags
        Assert.Equal(4, shared.Count);
        var units = shared.Sum(e => e.Units);
        Assert.Equal(log.Count(e => e.StartsWith("channels:", StringComparison.Ordinal)
            || e.StartsWith("uploads:", StringComparison.Ordinal) || e.StartsWith("details:", StringComparison.Ordinal)), units);
        return units;
    }

    private static List<QuotaLedgerEntry> SharedLedger(CollectorPassHarness h) =>
        [.. h.All<QuotaLedgerEntry>().Where(e => e.Bucket == QuotaBucket.Shared)];

    private static SyntheticWorld SharedWorld() => SyntheticWorld.FromChannels([
        new SyntheticChannel("FIXTURE_UCstale", "FIXTURE_UUstale", Now.AddDays(-400), 100, ["q"], null,
            [new SyntheticVideo("FIXTURE_vfinished", Now.AddDays(-29), 5_000)]),
        new SyntheticChannel("FIXTURE_UCfresh", "FIXTURE_UUfresh", Now.AddDays(-400), 100, ["q"], null,
            [new SyntheticVideo("FIXTURE_vold", Now.AddDays(-40), 5_000)]),
        EnrolmentTestHarness.Channel("cand1"), EnrolmentTestHarness.Channel("cand2"), EnrolmentTestHarness.Channel("cand3"),
    ]);

    // Two enrolled channels inside their uploads window: one 26 days stale for the sweep, one fresh. The stale one
    // has a finished video with stale flags and fresh text, confirmation and metadata, so only videos.list is due.
    private static (Guid StaleId, Guid FinishedId) SeedShared(CollectorPassHarness h, bool withCandidates)
    {
        var (stale, staleMeta) = EnrolledChannel("stale", Now.AddDays(-26));
        var (fresh, freshMeta) = EnrolledChannel("fresh", Now.AddDays(-1));
        var published = Now.AddDays(-29);
        var finished = new CohortVideo
        {
            VideoId = "FIXTURE_vfinished", CohortChannelId = stale.Id, FirstSeenAt = published,
            Status = VideoTrackingStatus.Finished, LastConfirmedAt = Now.AddDays(-1), Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(finished, published, h.Options.CurrentValue.Tracking.ToThresholds());
        h.Seed(stale, staleMeta, fresh, freshMeta, finished,
            new CohortVideoMetadata
            {
                CohortVideoId = finished.Id, PublishedAt = published, DurationSeconds = 600, RefreshedAt = Now.AddDays(-1),
                Source = DataSource.Fixture,
            },
            new CohortVideoFlags
            {
                CohortVideoId = finished.Id, MadeForKids = false, CategoryId = "27", RefreshedAt = Now.AddDays(-26),
                Source = DataSource.Fixture,
            },
            new CohortVideoText
            {
                CohortVideoId = finished.Id, Title = "A title", RefreshedAt = Now.AddDays(-1), Source = DataSource.Fixture,
            });
        if (withCandidates)
        {
            h.Seed([.. CandidateIds.Select(id => EnrolmentTestHarness.Candidate(id, Stratum))]);
        }

        return (stale.Id, finished.Id);
    }

    private static (CohortChannel Channel, CohortChannelMetadata Metadata) EnrolledChannel(string id, DateTimeOffset refreshed)
    {
        var channel = new CohortChannel
        {
            ChannelId = $"FIXTURE_UC{id}", StratumFormatId = Stratum, FirstFoundAt = Now.AddDays(-31),
            Status = CohortStatus.Enrolled, EnrolledAt = Now.AddDays(-30), LastConfirmedAt = refreshed,
            Source = DataSource.Fixture,
        };
        var metadata = new CohortChannelMetadata
        {
            CohortChannelId = channel.Id, AccountCreatedAt = Now.AddDays(-400), UploadsPlaylistId = $"FIXTURE_UU{id}",
            RefreshedAt = refreshed, Source = DataSource.Fixture,
        };
        return (channel, metadata);
    }
}
