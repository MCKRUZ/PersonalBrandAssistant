using System.Collections.Frozen;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The sweep keeps enrolled rows alive past the 30-day retention clocks, each row by its own clock, without
// touching anything tracking owns: no outcome, no deadline, and no miss except through the vanish rule.
public class ExistenceSweepStepTests
{
    private static readonly DateTimeOffset Stale = Start.AddDays(-26);
    private static readonly DateTimeOffset Fresh = Start.AddDays(-1);
    private readonly TrackingTestHarness _h = new();

    private async Task<ExistenceSweepRunResult> SweepAsync(IPublicChannelDataSource source)
    {
        await using var db = _h.Factory.CreateDbContext();
        return await new ExistenceSweepStep(db, source, new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance),
            _h.Options, _h.Clock, NullLogger<ExistenceSweepStep>.Instance).RunAsync(default);
    }

    private CohortChannel Enrolled(SyntheticWorld world, string id, DateTimeOffset confirmed, DateTimeOffset metadataAt)
    {
        var channel = _h.EnrolledChannel(world, $"FIXTURE_UC{id}", Start.AddDays(-50));
        _h.Update(db => db.CohortChannels.Find(channel.Id)!, c => c.LastConfirmedAt = confirmed);
        _h.Update(db => db.CohortChannelMetadata.Find(channel.Id)!, m => m.RefreshedAt = metadataAt);
        return channel;
    }

    private CohortVideo Finished(CohortChannel channel, SyntheticVideo synthetic, DateTimeOffset? confirmed, DateTimeOffset? metadataAt,
        DateTimeOffset? flagsAt = null, DateTimeOffset? textAt = null, VideoTrackingStatus status = VideoTrackingStatus.Finished)
    {
        var video = new CohortVideo
        {
            VideoId = synthetic.VideoId, CohortChannelId = channel.Id, FirstSeenAt = Start.AddDays(-40), Status = status,
            LastConfirmedAt = confirmed, Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(video, synthetic.PublishedAt, _h.T);
        var rows = new List<object> { video };
        if (metadataAt is { } m)
        {
            rows.Add(new CohortVideoMetadata { CohortVideoId = video.Id, PublishedAt = synthetic.PublishedAt, DurationSeconds = 600,
                RefreshedAt = m, Source = DataSource.Fixture });
        }

        if (flagsAt is { } f)
        {
            rows.Add(new CohortVideoFlags { CohortVideoId = video.Id, CategoryId = "1", RefreshedAt = f, Source = DataSource.Fixture });
        }

        if (textAt is { } t)
        {
            rows.Add(new CohortVideoText { CohortVideoId = video.Id, Title = "old", RefreshedAt = t, Source = DataSource.Fixture });
        }

        _h.Seed([.. rows]);
        return video;
    }

    private static SyntheticVideo V(string id, int durationSeconds = 600) =>
        Video(id, Start.AddDays(-40)) with { DurationSeconds = durationSeconds };

    [Fact]
    public async Task ExistenceSweep_RefreshesEachRowByItsOwnClock()
    {
        SyntheticVideo[] v = [V("meta"), V("fresh"), V("flags")];
        var world = World(Channel("a", v), Channel("b"));
        var a = Enrolled(world, "a", Fresh, Fresh);
        var b = Enrolled(world, "b", Fresh, Stale);
        Finished(a, v[0], Fresh, Stale, Fresh, Fresh);
        Finished(a, v[1], Fresh, Fresh, Fresh, Fresh);
        Finished(a, v[2], Fresh, Fresh, Stale, Fresh);
        var source = new RecordingPublicChannelDataSource(_h.Fixture(world));

        await SweepAsync(source);

        Assert.Equal([[v[0].VideoId]], source.StatsBatches);
        Assert.Equal([[v[2].VideoId]], source.DetailsBatches);
        Assert.Equal([["FIXTURE_UCb"]], source.ChannelBatches);
        var now = Start;
        Assert.Equal(now, _h.All<CohortVideoMetadata>().Single(m => m.CohortVideoId == _h.Video(v[0].VideoId).Id).RefreshedAt);
        Assert.Equal(Fresh, _h.All<CohortVideoMetadata>().Single(m => m.CohortVideoId == _h.Video(v[1].VideoId).Id).RefreshedAt);
        Assert.Equal(now, _h.All<CohortVideoFlags>().Single(f => f.CohortVideoId == _h.Video(v[2].VideoId).Id).RefreshedAt);
        Assert.Equal(now, _h.All<CohortChannelMetadata>().Single(m => m.CohortChannelId == b.Id).RefreshedAt);
        Assert.Equal(Fresh, _h.All<CohortChannelMetadata>().Single(m => m.CohortChannelId == a.Id).RefreshedAt);
    }

    [Fact]
    public async Task ExistenceSweep_CutoffIsStrict()
    {
        SyntheticVideo[] v = [V("edge"), V("older")];
        var world = World(Channel("a", v));
        var a = Enrolled(world, "a", Fresh, Fresh);
        Finished(a, v[0], Start.AddDays(-25), Fresh);
        Finished(a, v[1], Start.AddDays(-25).AddMinutes(-1), Fresh);
        var source = new RecordingPublicChannelDataSource(_h.Fixture(world));

        await SweepAsync(source);

        Assert.Equal([[v[1].VideoId]], source.StatsBatches);
    }

    [Fact]
    public async Task ExistenceSweep_SkipsCandidatesVanishedTrackingAndFlaglessRows()
    {
        SyntheticVideo[] v = [V("vanished"), V("tracking"), V("noflags")];
        var world = World(Channel("a", v), Channel("cand"), Channel("def"), Channel("rej"), Channel("gone"));
        var a = Enrolled(world, "a", Fresh, Fresh);
        Finished(a, v[0], Stale, Stale, Stale, Stale, VideoTrackingStatus.Vanished);
        Finished(a, v[1], Stale, Stale, null, null, VideoTrackingStatus.Tracking);
        Finished(a, v[2], Fresh, Fresh);
        foreach (var (id, status) in new[] { ("cand", CohortStatus.Candidate), ("def", CohortStatus.Deferred),
            ("rej", CohortStatus.Rejected), ("gone", CohortStatus.Vanished) })
        {
            _h.Seed(new CohortChannel
            {
                ChannelId = $"FIXTURE_UC{id}", StratumFormatId = Stratum, FirstFoundAt = Stale.AddDays(-5), Status = status,
                EnrolledAt = status == CohortStatus.Vanished ? Stale.AddDays(-4) : null, LastConfirmedAt = Stale,
                Source = DataSource.Fixture,
            });
        }

        var source = new RecordingPublicChannelDataSource(_h.Fixture(world));

        await SweepAsync(source);

        Assert.Empty(source.Log);
    }

    [Fact]
    public async Task ExistenceSweep_StatsReturned_SeenBookkeeping_SnapshotOncePerDay()
    {
        var synthetic = V("short", durationSeconds: 60) with { ListedPublishSkew = TimeSpan.FromDays(-1) };
        var world = World(Channel("a", synthetic));
        var a = Enrolled(world, "a", Fresh, Fresh);
        var seeded = Finished(a, synthetic, Stale, Stale);
        _h.Update(db => db.CohortVideos.Find(seeded.Id)!, x => x.ConsecutiveMisses = 1);
        var source = new RecordingPublicChannelDataSource(_h.Fixture(world));

        var first = await SweepAsync(source);
        _h.Clock.Advance(TimeSpan.FromHours(1));
        await SweepAsync(source);

        var video = _h.Video(synthetic.VideoId);
        Assert.Equal(1, first.VideosRefreshed);
        Assert.Single(source.StatsBatches);
        Assert.Equal(Start, video.LastConfirmedAt);
        Assert.Equal(Start, video.LastSeenAt);
        Assert.Equal(0, video.ConsecutiveMisses);
        Assert.True(video.LikelyShort);
        Assert.Equal(seeded.SettleBy, video.SettleBy);
        Assert.False(video.PublishTimeMismatch);
        Assert.Equal(Start, Assert.Single(_h.Snapshots(synthetic.VideoId)).CapturedAt);
        Assert.Empty(_h.All<CohortVideoOutcome>());
    }

    [Theory]
    [InlineData(AllOmittedBatchMode.EmptyList)]
    [InlineData(AllOmittedBatchMode.NotFound)]
    public async Task ExistenceSweep_StatsOmitted_SetsAbsentSince_NoMiss(AllOmittedBatchMode mode)
    {
        var synthetic = V("hidden");
        var world = World(Channel("a", synthetic));
        var a = Enrolled(world, "a", Fresh, Fresh);
        Finished(a, synthetic, Stale, Stale, Fresh, Fresh);
        var withheld = new[] { synthetic.VideoId }.ToFrozenSet(StringComparer.Ordinal);
        var behaviour = new FixtureSourceBehaviour { AllOmittedBatch = mode, StatsWithheldVideoIds = withheld };

        var result = await SweepAsync(_h.Fixture(world, behaviour));

        var video = _h.Video(synthetic.VideoId);
        Assert.Equal(1, result.VideosOmitted);
        Assert.Equal(Start, video.AbsentSince);
        Assert.Equal(0, video.ConsecutiveMisses);
        Assert.Empty(_h.Snapshots(synthetic.VideoId));

        var tracking = new RecordingPublicChannelDataSource(_h.Fixture(world, behaviour));
        await _h.RunAsync(tracking);
        Assert.Contains(tracking.DetailsBatches, b => b.Contains(synthetic.VideoId));
    }

    [Fact]
    public async Task ExistenceSweep_DetailsOmitted_WritesNothing()
    {
        var synthetic = V("nodetails");
        var world = World(Channel("a", synthetic));
        var a = Enrolled(world, "a", Fresh, Fresh);
        Finished(a, synthetic, Fresh, Fresh, Stale, Fresh);
        var behaviour = new FixtureSourceBehaviour
        {
            DetailsWithheldVideoIds = new[] { synthetic.VideoId }.ToFrozenSet(StringComparer.Ordinal),
        };

        await SweepAsync(_h.Fixture(world, behaviour));

        var video = _h.Video(synthetic.VideoId);
        Assert.Null(video.AbsentSince);
        Assert.Equal(Stale, _h.All<CohortVideoFlags>().Single().RefreshedAt);
        Assert.Equal(Fresh, video.LastConfirmedAt);
    }

    [Fact]
    public async Task ExistenceSweep_ChannelsNotFound_CountsAsOmitted_UpstreamCountsNothing()
    {
        var world = World(Channel("a"), Channel("b"));
        Enrolled(world, "a", Stale, Fresh);
        Enrolled(world, "b", Stale, Fresh);
        var source = new ScriptedPublicChannelDataSource
        {
            OnGetChannels = _ => Task.FromResult(
                PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(PublicChannelErrorCodes.Upstream)),
        };

        await SweepAsync(source);
        Assert.All(new[] { "a", "b" }, id => Assert.Null(_h.Tracking($"FIXTURE_UC{id}")?.LastChannelCheckOn));

        source.OnGetChannels = _ => Task.FromResult(
            PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(PublicChannelErrorCodes.NotFound));
        var first = await SweepAsync(source);
        Assert.Equal(2, first.ChannelMissesCounted);
        Assert.All(new[] { "a", "b" }, id =>
        {
            Assert.Equal(1, _h.Tracking($"FIXTURE_UC{id}")!.ConsecutiveMisses);
            Assert.Equal(Start, _h.Tracking($"FIXTURE_UC{id}")!.AbsentSince);
        });

        _h.Clock.Advance(TimeSpan.FromDays(1));
        var second = await SweepAsync(source);
        Assert.Equal(2, second.ChannelsVanished);
        Assert.All(_h.All<CohortChannel>(), c => Assert.Equal(CohortStatus.Vanished, c.Status));
    }

    [Fact]
    public async Task ExistenceSweep_BatchStatsStop_SharedStillRuns()
    {
        var synthetic = V("quota");
        var world = World(Channel("a", synthetic));
        var a = Enrolled(world, "a", Stale, Fresh);
        Finished(a, synthetic, Stale, Stale);
        var fixture = _h.Fixture(world);
        var source = new ScriptedPublicChannelDataSource
        {
            OnGetVideoStats = _ => Task.FromResult(
                PublicChannelErrorCodes.Failure<IReadOnlyList<VideoStats>>(PublicChannelErrorCodes.QuotaExceeded)),
            OnGetChannels = ids => fixture.GetChannelsAsync(ids, default),
        };

        var result = await SweepAsync(source);

        Assert.Equal(PublicChannelErrorCodes.QuotaExceeded, result.StatsStopCode);
        Assert.Null(result.SharedStopCode);
        Assert.Equal(1, result.ChannelsSeen);
        Assert.Equal(Start, _h.ChannelRow("FIXTURE_UCa").LastConfirmedAt);
        Assert.Equal(Stale, _h.Video(synthetic.VideoId).LastConfirmedAt);
    }

    [Fact]
    public async Task ExistenceSweep_Batches50_KeyedById()
    {
        var videos = Enumerable.Range(0, 60).Select(i => V($"b{i:D2}")).ToArray();
        var world = World(Channel("a", videos));
        var a = Enrolled(world, "a", Fresh, Fresh);
        foreach (var video in videos)
        {
            Finished(a, video, Stale, Fresh);
        }

        var fixture = _h.Fixture(world);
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

        var result = await SweepAsync(source);

        Assert.Equal([50, 10], batches);
        Assert.Equal(60, result.VideosRefreshed);
        Assert.All(_h.All<CohortVideo>(), v => Assert.Equal(Start, v.LastConfirmedAt));
    }
}
