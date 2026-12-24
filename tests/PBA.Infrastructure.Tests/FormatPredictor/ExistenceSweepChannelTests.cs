using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.ExistenceSweepTestRows;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The sweep's channel checks, its bucket stops and its save fallback. Past a channel's uploads window the sweep
// is its only checker, so a channel it skips wrongly is one retention deletes or a vanish nobody counts.
public class ExistenceSweepChannelTests
{
    private readonly ExistenceSweepTestRows _rows = new();

    private TrackingTestHarness H => _rows.H;

    private static readonly DateOnly Today = QuotaDay.For(Start);

    /// <summary>Every added or modified entity of each save, captured as the save starts.</summary>
    private sealed class RecordSaves : SaveChangesInterceptor
    {
        public List<List<object>> Saves { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Saves.Add([.. eventData.Context!.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified).Select(e => e.Entity)]);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ThrowOnMetadataFor(Guid videoId) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<CohortVideoMetadata>()
                .Any(e => e.State is EntityState.Added or EntityState.Modified && e.Entity.CohortVideoId == videoId)
                ? throw new InvalidOperationException("simulated save failure for one video")
                : ValueTask.FromResult(result);
    }

    private static Task<Result<IReadOnlyList<ChannelFacts>>> NoChannels(IReadOnlyList<string> _) =>
        Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success([]));

    [Fact]
    public async Task ExistenceSweep_AbsentSinceSet_NotSwept()
    {
        var synthetic = V("absent");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var video = _rows.Finished(a, synthetic, Stale, Stale);
        H.Update(db => db.CohortVideos.Find(video.Id)!, v => v.AbsentSince = Fresh);
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        await _rows.SweepAsync(source);

        Assert.Empty(source.StatsBatches);
        Assert.Equal(Stale, H.Video(synthetic.VideoId).LastConfirmedAt);
    }

    [Fact]
    public async Task ExistenceSweep_EnrolledChannelOmittedOnce_NotVanished_TwiceVanished()
    {
        SyntheticVideo[] v = [V("done"), Video("live", Start.AddDays(-3))];
        var world = World(Channel("a", v));
        var a = _rows.Enrolled(world, "a", Stale, Fresh);
        _rows.Finished(a, v[0], Fresh, Fresh, Fresh, Fresh);
        H.TrackedVideo(a, v[1]);
        var source = new ScriptedPublicChannelDataSource { OnGetChannels = NoChannels };

        var first = await _rows.SweepAsync(source);
        Assert.Equal(1, first.ChannelMissesCounted);
        Assert.Equal(1, H.Tracking("FIXTURE_UCa")!.ConsecutiveMisses);
        Assert.Equal(CohortStatus.Enrolled, H.ChannelRow("FIXTURE_UCa").Status);
        Assert.All(H.All<CohortVideo>(), x => Assert.NotEqual(VideoTrackingStatus.Vanished, x.Status));

        H.Clock.Advance(TimeSpan.FromDays(1));
        var saves = new RecordSaves();
        var second = await _rows.SweepAsync(source, saves);

        Assert.Equal(1, second.ChannelsVanished);
        Assert.Equal(CohortStatus.Vanished, H.ChannelRow("FIXTURE_UCa").Status);
        Assert.All(H.All<CohortVideo>(), x => Assert.Equal(VideoTrackingStatus.Vanished, x.Status));
        var save = Assert.Single(saves.Saves);
        Assert.Single(save.OfType<CohortChannel>(), c => c.Status == CohortStatus.Vanished);
        Assert.Equal(2, save.OfType<CohortVideo>().Count(x => x.Status == VideoTrackingStatus.Vanished));
        Assert.Empty(H.All<CohortVideoOutcome>());
        Assert.Equal(0, source.VideoStatsCalls + source.VideoDetailsCalls);
    }

    [Fact]
    public async Task ExistenceSweep_ChannelPastUploadsWindow_StillChecked()
    {
        var world = World(Channel("closed"));
        var closed = _rows.Enrolled(world, "closed", Stale, Fresh);
        H.Seed(RetentionTestData.Tracking(closed, Start.AddDays(-50)));
        H.Update(db => db.CohortChannelTracking.Find(closed.Id)!, t => t.WindowClosedAt = Start.AddDays(-2));
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        var result = await _rows.SweepAsync(source);

        Assert.Equal([["FIXTURE_UCclosed"]], source.ChannelBatches);
        Assert.Equal(1, result.ChannelsSeen);
        Assert.Equal(Start, H.ChannelRow("FIXTURE_UCclosed").LastConfirmedAt);
    }

    [Fact]
    public async Task ExistenceSweep_ChannelCheckedByTrackingToday_Skipped()
    {
        var world = World(Channel("checked"), Channel("unchecked"));
        var checkedToday = _rows.Enrolled(world, "checked", Stale, Stale);
        var notChecked = _rows.Enrolled(world, "unchecked", Stale, Stale);
        H.Seed(RetentionTestData.Tracking(checkedToday, Start.AddDays(-50)), RetentionTestData.Tracking(notChecked, Start.AddDays(-50)));
        H.Update(db => db.CohortChannelTracking.Find(checkedToday.Id)!, t => t.LastChannelCheckOn = Today);
        H.Update(db => db.CohortChannelTracking.Find(notChecked.Id)!, t => t.LastChannelCheckOn = Today.AddDays(-1));
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        await _rows.SweepAsync(source);

        Assert.Equal([["FIXTURE_UCunchecked"]], source.ChannelBatches);
        Assert.Equal(Stale, H.ChannelRow("FIXTURE_UCchecked").LastConfirmedAt);
    }

    [Fact]
    public async Task ExistenceSweep_ChannelReturned_RefreshSavedWithVanishRule()
    {
        var world = World(Channel("a"));
        var a = _rows.Enrolled(world, "a", Stale, Stale);
        var saves = new RecordSaves();

        await _rows.SweepAsync(H.Fixture(world), saves);

        var save = Assert.Single(saves.Saves);
        Assert.Single(save.OfType<CohortChannelMetadata>(), m => m.CohortChannelId == a.Id && m.RefreshedAt == Start);
        Assert.Single(save.OfType<CohortChannelSnapshot>(), x => x.CohortChannelId == a.Id && x.CapturedOn == Today);
        Assert.Single(save.OfType<CohortChannel>(), c => c.Id == a.Id && c.LastConfirmedAt == Start);
        Assert.Single(save.OfType<CohortChannelTracking>(), t => t.CohortChannelId == a.Id && t.LastChannelCheckOn == Today);
    }

    [Theory]
    [MemberData(nameof(ErrorCodeData.StepEndings), MemberType = typeof(ErrorCodeData))]
    public async Task ExistenceSweep_EveryStepEnding_SharedStops_StatsAlreadyDone(string code)
    {
        var synthetic = V("stats");
        var world = World(Channel("a", synthetic));
        var a = _rows.Enrolled(world, "a", Stale, Fresh);
        _rows.Finished(a, synthetic, Stale, Fresh, Stale, Fresh);
        var fixture = H.Fixture(world);
        var source = new ScriptedPublicChannelDataSource
        {
            OnGetVideoStats = ids => fixture.GetVideoStatsAsync(ids, default),
            OnGetChannels = _ => Task.FromResult(
                PublicChannelErrorCodes.Failure<IReadOnlyList<ChannelFacts>>(code)),
            OnGetVideoDetails = ids => fixture.GetVideoDetailsAsync(ids, default),
        };

        var result = await _rows.SweepAsync(source);

        Assert.Null(result.StatsStopCode);
        Assert.Equal(code, result.SharedStopCode);
        Assert.Equal(1, result.VideosRefreshed);
        Assert.Equal(Start, H.Video(synthetic.VideoId).LastConfirmedAt);
        Assert.Equal(0, source.VideoDetailsCalls);
        Assert.Equal(Stale, H.All<CohortVideoFlags>().Single().RefreshedAt);
    }

    [Fact]
    public async Task ExistenceSweep_SaveFailsForOneVideo_OnlyThatVideoSkipped()
    {
        SyntheticVideo[] v = [V("bad"), V("good")];
        var world = World(Channel("a", v));
        var a = _rows.Enrolled(world, "a", Fresh, Fresh);
        var bad = _rows.Finished(a, v[0], Stale, Stale);
        var good = _rows.Finished(a, v[1], Stale, Stale);
        var source = new RecordingPublicChannelDataSource(H.Fixture(world));

        var result = await _rows.SweepAsync(source, new ThrowOnMetadataFor(bad.Id));

        Assert.Single(source.StatsBatches);
        Assert.Equal(1, result.VideosRefreshed);
        Assert.Equal(Start, H.Video(v[1].VideoId).LastConfirmedAt);
        Assert.Equal(Start, H.All<CohortVideoMetadata>().Single(m => m.CohortVideoId == good.Id).RefreshedAt);
        Assert.Single(H.Snapshots(v[1].VideoId));
        Assert.Equal(Stale, H.Video(v[0].VideoId).LastConfirmedAt);
        Assert.Equal(Stale, H.All<CohortVideoMetadata>().Single(m => m.CohortVideoId == bad.Id).RefreshedAt);
        Assert.Empty(H.Snapshots(v[0].VideoId));
    }
}
