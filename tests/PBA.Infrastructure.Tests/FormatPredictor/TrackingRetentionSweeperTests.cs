using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Pgvector.EntityFrameworkCore;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.RetentionTestData;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Retention for the slice 3 tracking tables, against real Postgres. Parents' clocks are always earlier than
// their children's in real data, so a test of a child's own clock gives it an old clock under a young parent.
public class TrackingRetentionSweeperTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly DateTimeOffset Expired30 = Now.AddDays(-29) - Minute;
    private static readonly DateTimeOffset Kept30 = Now.AddDays(-29) + Minute;
    private static readonly DateTimeOffset ExpiredApproved = Now.AddMonths(-36).AddDays(1) - Minute;
    private static readonly DateTimeOffset KeptApproved = Now.AddMonths(-36).AddDays(1) + Minute;

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateContext();
        await TruncateAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task SeedAsync(params object[] rows)
    {
        await using var db = fixture.CreateContext();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private async Task<RetentionRun> SweepAsync(bool approved = false, bool confirmRevoked = false, DateTimeOffset? at = null,
        ApplicationDbContext? context = null, FormatPredictorRetentionOptions? retention = null)
    {
        await using var db = context ?? fixture.CreateContext();
        return await new RetentionSweeper(db, Options(approved, confirmRevoked, retention), new TestClock(at ?? Now),
            NullLogger<RetentionSweeper>.Instance).SweepAsync(default);
    }

    private async Task<HashSet<Guid>> IdsAsync<T>(Func<T, Guid> id) where T : class
    {
        await using var db = fixture.CreateContext();
        return (await db.Set<T>().AsNoTracking().ToListAsync()).Select(id).ToHashSet();
    }

    private async Task<HashSet<(Guid VideoId, int Day)>> OutcomeKeysAsync()
    {
        await using var db = fixture.CreateContext();
        return (await db.CohortVideoOutcomes.AsNoTracking().ToListAsync()).Select(o => (o.CohortVideoId, o.Day)).ToHashSet();
    }

    private async Task<CohortVideo> VideoAsync(Guid id)
    {
        await using var db = fixture.CreateContext();
        return await db.CohortVideos.AsNoTracking().SingleAsync(v => v.Id == id);
    }

    private static CohortChannel LiveChannel(Guid formatId)
    {
        var channel = Channel(formatId, Now.AddDays(-2), CohortStatus.Enrolled, lastConfirmedAt: Now);
        channel.EnrolledAt = Now.AddDays(-2);
        return channel;
    }

    // A young, confirmed parent, so no child under test is reached through a cascade.
    private async Task<(FormatDefinition Format, CohortChannel Channel)> SeedLiveChannelAsync()
    {
        var format = Format(Now.AddDays(-100));
        var channel = LiveChannel(format.Id);
        await SeedAsync(format, channel);
        return (format, channel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sweep_VideoMetadataFlagsText_DeletedAt29Days_ApprovalNeverLengthens(bool approved)
    {
        var (_, channel) = await SeedLiveChannelAsync();
        var (a, b) = (Video(channel, Now.AddDays(-1), lastConfirmedAt: Now), Video(channel, Now.AddDays(-1), lastConfirmedAt: Now));
        await SeedAsync(a, b, VideoMetadata(a, Expired30), VideoFlags(a, Expired30), VideoText(a, Expired30),
            VideoMetadata(b, Kept30), VideoFlags(b, Kept30), VideoText(b, Kept30));

        await SweepAsync(approved);

        Assert.Equal([b.Id], await IdsAsync<CohortVideoMetadata>(m => m.CohortVideoId));
        Assert.Equal([b.Id], await IdsAsync<CohortVideoFlags>(f => f.CohortVideoId));
        Assert.Equal([b.Id], await IdsAsync<CohortVideoText>(t => t.CohortVideoId));
        Assert.Equal(new HashSet<Guid> { a.Id, b.Id }, await IdsAsync<CohortVideo>(v => v.Id));
    }

    [Fact]
    public async Task Sweep_VideoText_UsesTextDays_NotMetadataDays()
    {
        var (_, channel) = await SeedLiveChannelAsync();
        var video = Video(channel, Now.AddDays(-1), lastConfirmedAt: Now);
        await SeedAsync(video, VideoText(video, Now.AddDays(-19) - Minute), VideoMetadata(video, Now.AddDays(-19) - Minute));

        await SweepAsync(retention: new() { TextDays = 20 });

        Assert.Empty(await IdsAsync<CohortVideoText>(t => t.CohortVideoId));
        Assert.Equal([video.Id], await IdsAsync<CohortVideoMetadata>(m => m.CohortVideoId));
    }

    [Fact]
    public async Task Sweep_VideoStatisticsUnapproved_DeletedAt29Days_KeptJustBefore()
    {
        var (_, channel) = await SeedLiveChannelAsync();
        var (a, b) = (Video(channel, Now.AddDays(-1), lastConfirmedAt: Now), Video(channel, Now.AddDays(-1), lastConfirmedAt: Now));
        var kept = VideoSnapshot(b, Kept30);
        await SeedAsync(a, b, VideoSnapshot(a, Expired30), kept);

        await SweepAsync();

        Assert.Equal([kept.Id], await IdsAsync<CohortVideoSnapshot>(s => s.Id));
    }

    [Fact]
    public async Task Sweep_VideoStatisticsApproved_KeyedOnVideoConfirmation()
    {
        var format = Format(Now.AddDays(-100));
        var staleChannel = Channel(format.Id, Now.AddDays(-70), CohortStatus.Enrolled, lastConfirmedAt: Now.AddDays(-40));
        var freshChannel = Channel(format.Id, Now.AddDays(-70), CohortStatus.Enrolled, lastConfirmedAt: Now);
        var keptByVideo = Video(staleChannel, Now.AddDays(-65), lastConfirmedAt: Now.AddDays(-2));
        var stale = Video(freshChannel, Now.AddDays(-65), lastConfirmedAt: Expired30);
        var never = Video(freshChannel, Now.AddDays(-65), lastConfirmedAt: null);
        var fresh = Video(freshChannel, Now.AddDays(-65), lastConfirmedAt: Kept30);
        var (keptOld, keptFresh) = (VideoSnapshot(keptByVideo, Now.AddDays(-60)), VideoSnapshot(fresh, Now.AddDays(-10)));
        await SeedAsync(format, staleChannel, freshChannel, keptByVideo, stale, never, fresh, keptOld, keptFresh,
            VideoSnapshot(stale, Now.AddDays(-10)), VideoSnapshot(never, Now.AddDays(-10)),
            VideoMetadata(keptByVideo, Now), VideoMetadata(stale, Now), VideoMetadata(never, Now), VideoMetadata(fresh, Now));

        await SweepAsync(approved: true);

        Assert.Equal(new HashSet<Guid> { keptOld.Id, keptFresh.Id }, await IdsAsync<CohortVideoSnapshot>(s => s.Id));
        Assert.Equal(new HashSet<Guid> { keptByVideo.Id, stale.Id, never.Id, fresh.Id },
            await IdsAsync<CohortVideoMetadata>(m => m.CohortVideoId));
    }

    [Fact]
    public async Task Sweep_VideoStatisticsApproved_PastApprovedMonths_Deleted()
    {
        var (_, channel) = await SeedLiveChannelAsync();
        var (a, b) = (Video(channel, Now.AddDays(-1), lastConfirmedAt: Now), Video(channel, Now.AddDays(-1), lastConfirmedAt: Now));
        var kept = VideoSnapshot(b, KeptApproved);
        await SeedAsync(a, b, VideoSnapshot(a, ExpiredApproved), kept);

        await SweepAsync(approved: true);

        Assert.Equal([kept.Id], await IdsAsync<CohortVideoSnapshot>(s => s.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sweep_OutcomeVideoAndTracking_EachDeletedOnOwnDerivedClock(bool approved)
    {
        var (old, young) = approved ? (ExpiredApproved, KeptApproved) : (Expired30, Kept30);
        var (format, channel) = await SeedLiveChannelAsync();
        var oldVideo = Video(channel, old, lastConfirmedAt: Now);
        var youngVideo = Video(channel, Now, lastConfirmedAt: Now);
        var (oldTracked, youngTracked) = (LiveChannel(format.Id), LiveChannel(format.Id));
        await SeedAsync([oldVideo, youngVideo, Outcome(youngVideo, 7, old), Outcome(youngVideo, 14, young),
            oldTracked, youngTracked, Tracking(oldTracked, old), Tracking(youngTracked, young), .. Tree(oldVideo, Now)]);

        var run = await SweepAsync(approved);

        Assert.Equal([youngVideo.Id], await IdsAsync<CohortVideo>(v => v.Id));
        Assert.Empty(await IdsAsync<CohortVideoMetadata>(m => m.CohortVideoId));
        Assert.Empty(await IdsAsync<CohortVideoFlags>(f => f.CohortVideoId));
        Assert.Empty(await IdsAsync<CohortVideoText>(t => t.CohortVideoId));
        Assert.Empty(await IdsAsync<CohortVideoSnapshot>(s => s.Id));
        Assert.Equal([(youngVideo.Id, 14)], await OutcomeKeysAsync());
        Assert.Equal([youngTracked.Id], await IdsAsync<CohortChannelTracking>(t => t.CohortChannelId));
        Assert.Equal(new HashSet<Guid> { channel.Id, oldTracked.Id, youngTracked.Id }, await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Equal(1, run.DeletedByTable["CohortVideos"]);
        Assert.Equal(1, run.DeletedByTable["CohortVideoOutcomes"]);
        Assert.Equal(1, run.DeletedByTable["CohortChannelTracking"]);
    }

    // Reversing the order would cascade the children away with their parents and count them 0.
    [Fact]
    public async Task Sweep_DerivedChildrenBeforeParents_EachCountedUnderOwnTable()
    {
        var format = Format(Now.AddDays(-100));
        var channel = Channel(format.Id, Expired30, CohortStatus.Enrolled, lastConfirmedAt: Now);
        var video = Video(channel, Expired30, lastConfirmedAt: Now);
        await SeedAsync(format, channel, Tracking(channel, Expired30), video, Outcome(video, 7, Expired30));

        var run = await SweepAsync();

        Assert.Empty(await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Empty(await IdsAsync<CohortVideo>(v => v.Id));
        Assert.Empty(await OutcomeKeysAsync());
        Assert.Empty(await IdsAsync<CohortChannelTracking>(t => t.CohortChannelId));
        Assert.Equal(1, run.DeletedByTable["CohortVideoOutcomes"]);
        Assert.Equal(1, run.DeletedByTable["CohortVideos"]);
        Assert.Equal(1, run.DeletedByTable["CohortChannelTracking"]);
        Assert.Equal(1, run.DeletedByTable["CohortChannels"]);
    }

    // Every row is minutes or days old, so only the vanish rule can delete anything here.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retention_VanishedVideoOrChannel_AllRawRowsGoNextRun_OutcomeStays(bool approved)
    {
        var (format, a) = await SeedLiveChannelAsync();
        var recent = Now.AddMinutes(-5);
        var gone = Video(a, Now.AddDays(-5), VideoTrackingStatus.Vanished, lastConfirmedAt: Now.AddDays(-3));
        (gone.VanishedAt, gone.AbsentSince, gone.LastSeenAt) = (Now.AddHours(-1), Now.AddDays(-2), Now.AddDays(-3));
        var alive = Video(a, Now.AddDays(-5), lastConfirmedAt: Now);
        var b = Channel(format.Id, Now.AddDays(-2), CohortStatus.Vanished, lastConfirmedAt: Now);
        var orphan = Video(b, Now.AddDays(-5), lastConfirmedAt: Now);
        await SeedAsync([Tracking(a, Now.AddDays(-1)), gone, alive, b, Snapshot(b, recent), Tracking(b, Now.AddDays(-1)), orphan,
            .. Tree(gone, recent), VideoSnapshot(gone, Now.AddDays(-1)), Outcome(gone, 14, recent, ReadingStatus.Missing),
            .. Tree(alive, recent), VideoSnapshot(alive, Now.AddDays(-1)), .. Tree(orphan, recent)]);

        var run = await SweepAsync(approved);

        Assert.Equal([alive.Id], await IdsAsync<CohortVideoSnapshot>(s => s.CohortVideoId));
        Assert.Equal(2, (await IdsAsync<CohortVideoSnapshot>(s => s.Id)).Count);
        Assert.Equal([alive.Id], await IdsAsync<CohortVideoMetadata>(m => m.CohortVideoId));
        Assert.Equal([alive.Id], await IdsAsync<CohortVideoFlags>(f => f.CohortVideoId));
        Assert.Equal([alive.Id], await IdsAsync<CohortVideoText>(t => t.CohortVideoId));
        Assert.Empty(await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Equal(new HashSet<Guid> { gone.Id, alive.Id, orphan.Id }, await IdsAsync<CohortVideo>(v => v.Id));
        var readBack = await VideoAsync(gone.Id);
        Assert.Equal((gone.VanishedAt, gone.AbsentSince, gone.LastSeenAt), (readBack.VanishedAt, readBack.AbsentSince, readBack.LastSeenAt));
        Assert.Equal(new HashSet<(Guid, int)> { (gone.Id, 7), (gone.Id, 14), (orphan.Id, 7), (alive.Id, 7) }, await OutcomeKeysAsync());
        Assert.Equal(new HashSet<Guid> { a.Id, b.Id }, await IdsAsync<CohortChannelTracking>(t => t.CohortChannelId));
        Assert.Equal(new HashSet<Guid> { a.Id, b.Id }, await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Equal(3, run.DeletedByTable["CohortVideoSnapshots"]);
        Assert.Equal(2, run.DeletedByTable["CohortVideoMetadata"]);
        Assert.Equal(2, run.DeletedByTable["CohortVideoFlags"]);
        Assert.Equal(2, run.DeletedByTable["CohortVideoText"]);
    }

    // An enrolled channel with a young tracking row, a young video and a young full tree under it.
    private async Task<(CohortChannel Channel, CohortVideo Video)> SeedCohortTreeAsync(Guid formatId, DateTimeOffset firstFoundAt)
    {
        var channel = Channel(formatId, firstFoundAt, CohortStatus.Enrolled, lastConfirmedAt: Now);
        channel.EnrolledAt = firstFoundAt.AddDays(1);
        var video = Video(channel, Now.AddDays(-3), lastConfirmedAt: Now);
        var at = Now.AddHours(-1);
        await SeedAsync([channel, Tracking(channel, Now.AddDays(-27)), video, .. Tree(video, at), Outcome(video, 14, at)]);
        return (channel, video);
    }

    // Asserted by IDs, not counts: rows removed by a database cascade are not counted.
    private async Task AssertOnlyTreesRemainAsync(params (CohortChannel Channel, CohortVideo Video)[] trees)
    {
        var channels = trees.Select(t => t.Channel.Id).ToHashSet();
        var videos = trees.Select(t => t.Video.Id).ToHashSet();
        Assert.Equal(channels, await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Equal(channels, await IdsAsync<CohortChannelTracking>(t => t.CohortChannelId));
        Assert.Equal(videos, await IdsAsync<CohortVideo>(v => v.Id));
        Assert.Equal(videos, await IdsAsync<CohortVideoMetadata>(m => m.CohortVideoId));
        Assert.Equal(videos, await IdsAsync<CohortVideoFlags>(f => f.CohortVideoId));
        Assert.Equal(videos, await IdsAsync<CohortVideoText>(t => t.CohortVideoId));
        Assert.Equal(videos, await IdsAsync<CohortVideoSnapshot>(s => s.CohortVideoId));
        Assert.Equal(videos.SelectMany(v => new[] { (v, 7), (v, 14) }).ToHashSet(), await OutcomeKeysAsync());
    }

    [Fact]
    public async Task Sweep_Unapproved_EnrolledCohortTree_DeletedAtFirstFoundPlus29Days()
    {
        var format = Format(Now.AddDays(-100));
        await SeedAsync(format);
        await SeedCohortTreeAsync(format.Id, Expired30);
        var control = await SeedCohortTreeAsync(format.Id, Kept30);

        await SweepAsync();

        await AssertOnlyTreesRemainAsync(control);
    }

    [Fact]
    public async Task Sweep_Approved_EnrolledCohortTree_KeptPast30Days()
    {
        var format = Format(Now.AddDays(-100));
        await SeedAsync(format);
        var old = await SeedCohortTreeAsync(format.Id, Now.AddDays(-60));
        var control = await SeedCohortTreeAsync(format.Id, Kept30);

        await SweepAsync(approved: true);

        await AssertOnlyTreesRemainAsync(old, control);
    }

    [Fact]
    public async Task Sweep_GuardActive_VideoRowsHeldAtApprovedLimits_RawClocksAndVanishStillApply()
    {
        var format = Format(Now.AddDays(-100));
        var channel = Channel(format.Id, Now.AddDays(-70), CohortStatus.Enrolled, lastConfirmedAt: Now);
        var video = Video(channel, Now.AddDays(-60), lastConfirmedAt: Now.AddDays(-2));
        var snapshot = VideoSnapshot(video, Now.AddDays(-60));
        // Confirmed, so only the vanish rule (not the statistics rule) can take its snapshot.
        var vanished = Video(channel, Now.AddDays(-5), VideoTrackingStatus.Vanished, lastConfirmedAt: Now);
        await SeedAsync(format, channel, Tracking(channel, Now.AddDays(-65)), video, snapshot,
            Outcome(video, 14, Now.AddDays(-45)), VideoMetadata(video, Now.AddDays(-40)), VideoText(video, Now.AddDays(-40)),
            vanished, VideoSnapshot(vanished, Now.AddHours(-1)), CompletedRun(Now.AddHours(-1), approvedAtRun: true));

        var run = await SweepAsync(approved: false);

        Assert.True(run.ApprovalDependentDeletesSkipped);
        Assert.Equal([snapshot.Id], await IdsAsync<CohortVideoSnapshot>(s => s.Id));
        Assert.Equal([(video.Id, 14)], await OutcomeKeysAsync());
        Assert.Equal(new HashSet<Guid> { video.Id, vanished.Id }, await IdsAsync<CohortVideo>(v => v.Id));
        Assert.Equal([channel.Id], await IdsAsync<CohortChannelTracking>(t => t.CohortChannelId));
        Assert.Empty(await IdsAsync<CohortVideoMetadata>(m => m.CohortVideoId));
        Assert.Empty(await IdsAsync<CohortVideoText>(t => t.CohortVideoId));
    }

    [Fact]
    public async Task Sweep_OneVideoTableFails_OthersSwept_FailedTablesRecorded()
    {
        var (_, channel) = await SeedLiveChannelAsync();
        var vanished = Video(channel, Now.AddDays(-1), VideoTrackingStatus.Vanished);
        var live = Video(channel, Now.AddDays(-1), lastConfirmedAt: Now);
        var old = Now.AddDays(-40);
        await SeedAsync([vanished, live, .. Tree(vanished, Now.AddMinutes(-5)),
            VideoFlags(live, old), VideoMetadata(live, old), VideoText(live, old)]);
        var interceptor = new FailingDeleteInterceptor("CohortVideoFlags");
        var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(fixture.DataSource, o => o.UseVector()).AddInterceptors(interceptor).Options);

        var run = await SweepAsync(context: context);

        Assert.Equal(2, interceptor.Fired);
        Assert.Equal(["CohortVideoFlags"], run.FailedTables);
        Assert.Equal(new HashSet<Guid> { vanished.Id, live.Id }, await IdsAsync<CohortVideoFlags>(f => f.CohortVideoId));
        Assert.Empty(await IdsAsync<CohortVideoMetadata>(m => m.CohortVideoId));
        Assert.Empty(await IdsAsync<CohortVideoText>(t => t.CohortVideoId));
        Assert.Empty(await IdsAsync<CohortVideoSnapshot>(s => s.Id));
        Assert.NotNull(run.CompletedAt);
        Assert.Equal(2, run.DeletedByTable["CohortVideoMetadata"]);
    }
}
