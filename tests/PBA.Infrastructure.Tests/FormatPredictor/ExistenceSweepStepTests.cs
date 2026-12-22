using System.Collections.Frozen;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.ExistenceSweepTestRows;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The sweep keeps enrolled rows alive past the 30-day retention clocks, each row by its own clock, without
// touching anything tracking owns: no outcome, no deadline, and no miss except through the vanish rule.
public class ExistenceSweepStepTests
{
    private readonly ExistenceSweepTestRows _rows = new();

    private TrackingTestHarness H => _rows.H;

    [Fact]
    public async Task ExistenceSweep_RefreshesEachRowByItsOwnClock()
    {
        SyntheticVideo[] v = [V("meta"), V("fresh"), V("flags")];
        var world = World(Channel("a", v), Channel("b"));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var b = _rows.Enrolled(world, "b", Fresh, Stale);
        _rows.Finished(a, v[0], Fresh, Stale, Fresh, Fresh);
        _rows.Finished(a, v[1], Fresh, Fresh, Fresh, Fresh);
        _rows.Finished(a, v[2], Fresh, Fresh, Stale, Fresh);
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        await _rows.SweepAsync(source);

        Assert.Equal([[v[0].VideoId]], source.StatsBatches);
        Assert.Equal([[v[2].VideoId]], source.DetailsBatches);
        Assert.Equal([["FIXTURE_UCb"]], source.ChannelBatches);
        var now = Start;
        Assert.Equal(now, H.All<CohortVideoMetadata>().Single(m => m.CohortVideoId == H.Video(v[0].VideoId).Id).RefreshedAt);
        Assert.Equal(Fresh, H.All<CohortVideoMetadata>().Single(m => m.CohortVideoId == H.Video(v[1].VideoId).Id).RefreshedAt);
        Assert.Equal(now, H.All<CohortVideoFlags>().Single(f => f.CohortVideoId == H.Video(v[2].VideoId).Id).RefreshedAt);
        Assert.Equal(now, H.All<CohortChannelMetadata>().Single(m => m.CohortChannelId == b.Id).RefreshedAt);
        Assert.Equal(Fresh, H.All<CohortChannelMetadata>().Single(m => m.CohortChannelId == a.Id).RefreshedAt);
    }

    [Fact]
    public async Task ExistenceSweep_CutoffIsStrict()
    {
        // Each of the six clocks gets a row exactly at the cutoff (not due) and one a minute older (due), with
        // every other clock of that row fresh, so each comparison is pinned on its own.
        var edge = Start.AddDays(-25);
        var older = edge.AddMinutes(-1);
        SyntheticVideo[] v = [V("confirmEdge"), V("confirmOld"), V("metaEdge"), V("metaOld"),
            V("flagsEdge"), V("flagsOld"), V("textEdge"), V("textOld")];
        var world = World(Channel("a", v), Channel("confEdge"), Channel("confOld"), Channel("metaEdge"), Channel("metaOld"));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        _rows.Finished(a, v[0], edge, Fresh, Fresh, Fresh);
        _rows.Finished(a, v[1], older, Fresh, Fresh, Fresh);
        _rows.Finished(a, v[2], Fresh, edge, Fresh, Fresh);
        _rows.Finished(a, v[3], Fresh, older, Fresh, Fresh);
        _rows.Finished(a, v[4], Fresh, Fresh, edge, Fresh);
        _rows.Finished(a, v[5], Fresh, Fresh, older, Fresh);
        _rows.Finished(a, v[6], Fresh, Fresh, Fresh, edge);
        _rows.Finished(a, v[7], Fresh, Fresh, Fresh, older);
        _rows.Enrolled(world, "confEdge", edge, Fresh);
        _rows.Enrolled(world, "confOld", older, Fresh);
        _rows.Enrolled(world, "metaEdge", Fresh, edge);
        _rows.Enrolled(world, "metaOld", Fresh, older);
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        await _rows.SweepAsync(source);

        Assert.Equal(Sorted(v[1].VideoId, v[3].VideoId), Sorted([.. Assert.Single(source.StatsBatches)]));
        Assert.Equal(Sorted(v[5].VideoId, v[7].VideoId), Sorted([.. Assert.Single(source.DetailsBatches)]));
        Assert.Equal(Sorted("FIXTURE_UCconfOld", "FIXTURE_UCmetaOld"), Sorted([.. Assert.Single(source.ChannelBatches)]));
    }

    private static List<string> Sorted(params string[] ids) => [.. ids.Order(StringComparer.Ordinal)];

    [Fact]
    public async Task ExistenceSweep_SkipsCandidatesVanishedTrackingAndFlaglessRows()
    {
        SyntheticVideo[] v = [V("vanished"), V("tracking"), V("noflags")];
        var world = World(Channel("a", v), Channel("cand"), Channel("def"), Channel("rej"), Channel("gone"));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        _rows.Finished(a, v[0], Stale, Stale, Stale, Stale, VideoTrackingStatus.Vanished);
        _rows.Finished(a, v[1], Stale, Stale, null, null, VideoTrackingStatus.Tracking);
        _rows.Finished(a, v[2], Fresh, Fresh);
        foreach (var (id, status) in new[] { ("cand", CohortStatus.Candidate), ("def", CohortStatus.Deferred),
            ("rej", CohortStatus.Rejected), ("gone", CohortStatus.Vanished) })
        {
            H.Seed(new CohortChannel
            {
                ChannelId = $"FIXTURE_UC{id}", StratumFormatId = Stratum, FirstFoundAt = Stale.AddDays(-5), Status = status,
                EnrolledAt = status == CohortStatus.Vanished ? Stale.AddDays(-4) : null, LastConfirmedAt = Stale,
                Source = DataSource.Fixture,
            });
        }

        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        await _rows.SweepAsync(source);

        Assert.Empty(source.Log);
    }

    [Fact]
    public async Task ExistenceSweep_StatsReturned_SeenBookkeeping_SnapshotOncePerDay()
    {
        var synthetic = V("short", durationSeconds: 60) with { ListedPublishSkew = TimeSpan.FromDays(-1) };
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var seeded = _rows.Finished(a, synthetic, Stale, Stale);
        H.Update(db => db.CohortVideos.Find(seeded.Id)!, x => x.ConsecutiveMisses = 1);
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        var first = await _rows.SweepAsync(source);
        H.Clock.Advance(TimeSpan.FromHours(1));
        await _rows.SweepAsync(source);

        var video = H.Video(synthetic.VideoId);
        Assert.Equal(1, first.VideosRefreshed);
        Assert.Single(source.StatsBatches);
        Assert.Equal(Start, video.LastConfirmedAt);
        Assert.Equal(Start, video.LastSeenAt);
        Assert.Equal(0, video.ConsecutiveMisses);
        Assert.True(video.LikelyShort);
        Assert.Equal(seeded.SettleBy, video.SettleBy);
        Assert.False(video.PublishTimeMismatch);
        Assert.Equal(Start, Assert.Single(H.Snapshots(synthetic.VideoId)).CapturedAt);
        Assert.Empty(H.All<CohortVideoOutcome>());
    }

    [Theory]
    [InlineData(AllOmittedBatchMode.EmptyList)]
    [InlineData(AllOmittedBatchMode.NotFound)]
    public async Task ExistenceSweep_StatsOmitted_SetsAbsentSince_NoMiss(AllOmittedBatchMode mode)
    {
        var synthetic = V("hidden");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        _rows.Finished(a, synthetic, Stale, Stale, Fresh, Fresh);
        var withheld = new[] { synthetic.VideoId }.ToFrozenSet(StringComparer.Ordinal);
        var behaviour = new FixtureSourceBehaviour { AllOmittedBatch = mode, StatsWithheldVideoIds = withheld };

        var result = await _rows.SweepAsync(H.Fixture(world, behaviour));

        var video = H.Video(synthetic.VideoId);
        Assert.Equal(1, result.VideosOmitted);
        Assert.Equal(Start, video.AbsentSince);
        Assert.Equal(0, video.ConsecutiveMisses);
        Assert.Empty(H.Snapshots(synthetic.VideoId));

        var tracking = new RecordingPublicChannelDataSource(H.Fixture(world, behaviour));
        await H.RunAsync(tracking);
        Assert.Contains(tracking.DetailsBatches, b => b.Contains(synthetic.VideoId));
    }

    [Fact]
    public async Task ExistenceSweep_DetailsOmitted_WritesNothing()
    {
        var synthetic = V("nodetails");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        _rows.Finished(a, synthetic, Fresh, Fresh, Stale, Fresh);
        var behaviour = new FixtureSourceBehaviour
        {
            DetailsWithheldVideoIds = new[] { synthetic.VideoId }.ToFrozenSet(StringComparer.Ordinal),
        };

        await _rows.SweepAsync(H.Fixture(world, behaviour));

        var video = H.Video(synthetic.VideoId);
        Assert.Null(video.AbsentSince);
        Assert.Equal(Stale, H.All<CohortVideoFlags>().Single().RefreshedAt);
        Assert.Equal(Fresh, video.LastConfirmedAt);
    }

    [Fact]
    public async Task ExistenceSweep_ChannelsNotFound_CountsAsOmitted_UpstreamCountsNothing()
    {
        var world = World(Channel("a"), Channel("b"));
        _rows.Enrolled(world, "a", Stale, Fresh);
        _rows.Enrolled(world, "b", Stale, Fresh);
        var source = new ScriptedPublicChannelDataSource
        {
            OnGetChannels = _ => Task.FromResult(
                PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(PublicChannelErrorCodes.Upstream)),
        };

        await _rows.SweepAsync(source);
        Assert.All(new[] { "a", "b" }, id => Assert.Null(H.Tracking($"FIXTURE_UC{id}")?.LastChannelCheckOn));

        source.OnGetChannels = _ => Task.FromResult(
            PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(PublicChannelErrorCodes.NotFound));
        var first = await _rows.SweepAsync(source);
        Assert.Equal(2, first.ChannelMissesCounted);
        Assert.All(new[] { "a", "b" }, id =>
        {
            Assert.Equal(1, H.Tracking($"FIXTURE_UC{id}")!.ConsecutiveMisses);
            Assert.Equal(Start, H.Tracking($"FIXTURE_UC{id}")!.AbsentSince);
        });

        H.Clock.Advance(TimeSpan.FromDays(1));
        var second = await _rows.SweepAsync(source);
        Assert.Equal(2, second.ChannelsVanished);
        Assert.All(H.All<CohortChannel>(), c => Assert.Equal(CohortStatus.Vanished, c.Status));
    }

    [Fact]
    public async Task ExistenceSweep_BatchStatsStop_SharedStillRuns()
    {
        var synthetic = V("quota");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Stale, Fresh);
        _rows.Finished(a, synthetic, Stale, Stale);
        var fixture = H.Fixture(world);
        var source = new ScriptedPublicChannelDataSource
        {
            OnGetVideoStats = _ => Task.FromResult(
                PublicChannelErrorCodes.Failure<IReadOnlyList<VideoStats>>(PublicChannelErrorCodes.QuotaExceeded)),
            OnGetChannels = ids => fixture.GetChannelsAsync(ids, default),
        };

        var result = await _rows.SweepAsync(source);

        Assert.Equal(PublicChannelErrorCodes.QuotaExceeded, result.StatsStopCode);
        Assert.Null(result.SharedStopCode);
        Assert.Equal(1, result.ChannelsSeen);
        Assert.Equal(Start, H.ChannelRow("FIXTURE_UCa").LastConfirmedAt);
        Assert.Equal(Stale, H.Video(synthetic.VideoId).LastConfirmedAt);
    }

    [Fact]
    public async Task ExistenceSweep_Batches50_KeyedById()
    {
        var videos = Enumerable.Range(0, 60).Select(i => V($"b{i:D2}")).ToArray();
        var world = World(Channel("a", videos));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        foreach (var video in videos)
        {
            _rows.Finished(a, video, Stale, Fresh);
        }

        var fixture = H.Fixture(world);
        var batches = new List<int>();
        var source = new ScriptedPublicChannelDataSource
        {
            OnGetVideoStats = async ids =>
            {
                batches.Add(ids.Count);
                var answer = await fixture.GetVideoStatsAsync(ids, default);
                return Result<IReadOnlyList<VideoStats>>.Success([.. answer.Value!.Reverse()]);
            },
        };

        var result = await _rows.SweepAsync(source);

        Assert.Equal([50, 10], batches);
        Assert.Equal(60, result.VideosRefreshed);
        Assert.All(H.All<CohortVideo>(), v => Assert.Equal(Start, v.LastConfirmedAt));
    }
}
