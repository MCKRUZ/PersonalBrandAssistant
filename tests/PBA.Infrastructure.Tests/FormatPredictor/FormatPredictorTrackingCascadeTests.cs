using Microsoft.EntityFrameworkCore;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestRows;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Retention deletes with ExecuteDeleteAsync, which bypasses EF's change tracker, so only database-level
// cascades stop a child row outliving its parent. Also proves every column survives a round trip.
// Requires Docker.
public class FormatPredictorTrackingCascadeTests(ChannelAnalyticsDbFixture fixture)
    : IClassFixture<ChannelAnalyticsDbFixture>
{
    private sealed record TreeCounts(int Tracking, int Videos, int Metadata, int Flags, int Text, int Snapshots, int Outcomes);

    private static async Task<TreeCounts> CountAsync(ApplicationDbContext db, Guid channelId)
    {
        var videoIds = await db.CohortVideos.Where(v => v.CohortChannelId == channelId).Select(v => v.Id).ToListAsync();
        return new TreeCounts(
            await db.CohortChannelTracking.CountAsync(t => t.CohortChannelId == channelId),
            videoIds.Count,
            await db.CohortVideoMetadata.CountAsync(m => videoIds.Contains(m.CohortVideoId)),
            await db.CohortVideoFlags.CountAsync(f => videoIds.Contains(f.CohortVideoId)),
            await db.CohortVideoText.CountAsync(t => videoIds.Contains(t.CohortVideoId)),
            await db.CohortVideoSnapshots.CountAsync(s => videoIds.Contains(s.CohortVideoId)),
            await db.CohortVideoOutcomes.CountAsync(o => videoIds.Contains(o.CohortVideoId)));
    }

    private async Task<(CohortChannel Channel, CohortVideo[] Videos)[]> SeedTwoTreesAsync()
    {
        await using var db = fixture.CreateContext();
        var formatId = await SeedFormatAsync(db);
        var trees = new[] { AddChannelTree(db, formatId), AddChannelTree(db, formatId) };
        await db.SaveChangesAsync();
        return trees;
    }

    private static readonly TreeCounts FullTree = new(1, 2, 2, 2, 2, 4, 4);

    [Fact]
    public async Task DeleteChannel_CascadesThroughVideosToEveryTable()
    {
        var trees = await SeedTwoTreesAsync();
        var doomed = trees[0].Channel.Id;
        var doomedVideoIds = trees[0].Videos.Select(v => v.Id).ToList();

        await using (var db = fixture.CreateContext())
        {
            await db.CohortChannels.Where(c => c.Id == doomed).ExecuteDeleteAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(new TreeCounts(0, 0, 0, 0, 0, 0, 0), await CountAsync(db, doomed));
            // Rows keyed by the deleted videos are gone too, not just unreachable through the channel.
            Assert.Equal(0, await db.CohortVideoSnapshots.CountAsync(s => doomedVideoIds.Contains(s.CohortVideoId)));
            Assert.Equal(0, await db.CohortVideoOutcomes.CountAsync(o => doomedVideoIds.Contains(o.CohortVideoId)));
            Assert.Equal(FullTree, await CountAsync(db, trees[1].Channel.Id));
        }
    }

    [Fact]
    public async Task DeleteVideo_CascadesToItsChildren_TrackingAndSiblingsStay()
    {
        var trees = await SeedTwoTreesAsync();
        var (channel, videos) = trees[0];
        var doomed = videos[0].Id;

        await using (var db = fixture.CreateContext())
        {
            await db.CohortVideos.Where(v => v.Id == doomed).ExecuteDeleteAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(new TreeCounts(1, 1, 1, 1, 1, 2, 2), await CountAsync(db, channel.Id));
            Assert.False(await db.CohortVideoMetadata.AnyAsync(m => m.CohortVideoId == doomed));
            Assert.False(await db.CohortVideoOutcomes.AnyAsync(o => o.CohortVideoId == doomed));
            Assert.True(await db.CohortVideos.AnyAsync(v => v.Id == videos[1].Id));
            Assert.Equal(FullTree, await CountAsync(db, trees[1].Channel.Id));
        }
    }

    [Fact]
    public async Task RoundTrip_EveryColumnSet_ReadsBackEqual()
    {
        await using var seed = fixture.CreateContext();
        var channel = Channel(await SeedFormatAsync(seed));
        seed.CohortChannels.Add(channel);
        var video = Video(channel.Id);
        video.ConsecutiveMisses = 1;
        video.LastMissAt = T0.AddHours(1);
        video.LastConfirmedAt = T0.AddHours(2);
        video.LastSeenAt = T0.AddHours(3);
        video.AbsentSince = T0.AddHours(4);
        video.LastConfirmCheckOn = Day0.AddDays(2);
        video.VanishedAt = T0.AddHours(5);
        video.ReappearedAt = T0.AddHours(6);
        video.PublishTimeMismatch = true;
        video.LikelyShort = false;
        video.Status = VideoTrackingStatus.Vanished;
        var rows = FullRows(channel.Id, video.Id);
        seed.CohortVideos.Add(video);
        AddRows(seed, rows);
        await seed.SaveChangesAsync();

        await AssertRoundTripAsync(video, rows);
    }

    [Fact]
    public async Task RoundTrip_EveryNullableNull_ReadsBackNull()
    {
        await using var seed = fixture.CreateContext();
        var channel = Channel(await SeedFormatAsync(seed));
        seed.CohortChannels.Add(channel);
        var video = Video(channel.Id);
        var rows = new Rows(Metadata(video.Id), Flags(video.Id), Text(video.Id), Snapshot(video.Id, Day0),
            Outcome(video.Id, 14, ReadingStatus.Missing), Tracking(channel.Id));
        seed.CohortVideos.Add(video);
        AddRows(seed, rows);
        await seed.SaveChangesAsync();

        await AssertRoundTripAsync(video, rows);
        Assert.Null(video.LikelyShort);
        Assert.Null(rows.Outcome.EpochStartedOn);
    }

    private sealed record Rows(
        CohortVideoMetadata Metadata, CohortVideoFlags Flags, CohortVideoText Text, CohortVideoSnapshot Snapshot,
        CohortVideoOutcome Outcome, CohortChannelTracking Tracking);

    private static Rows FullRows(Guid channelId, Guid videoId)
    {
        var title = string.Concat(Enumerable.Repeat("Ünïcødé 標題 ", 30))[..300];
        return new Rows(
            new CohortVideoMetadata { CohortVideoId = videoId, PublishedAt = T0.AddMinutes(-7), DurationSeconds = 59, RefreshedAt = T0.AddDays(1), Source = DataSource.YouTubeApi },
            new CohortVideoFlags { CohortVideoId = videoId, MadeForKids = true, CategoryId = "22", RefreshedAt = T0.AddDays(2), Source = DataSource.YouTubeApi },
            new CohortVideoText { CohortVideoId = videoId, Title = title, RefreshedAt = T0.AddDays(3), Source = DataSource.YouTubeApi },
            new CohortVideoSnapshot { CohortVideoId = videoId, CapturedOn = Day0.AddDays(5), Views = 123_456_789_012, Likes = null, Comments = 0, CapturedAt = T0.AddDays(5), Source = DataSource.Fixture },
            new CohortVideoOutcome
            {
                CohortVideoId = videoId, Day = 14, SettledAt = T0.AddDays(15), DueAt = T0.AddDays(14), Status = ReadingStatus.Late,
                AgeHours = 339.75, Level1 = 1_000, Level2 = 10_000, Level3 = 100_000, ReachedLevel1 = true, ReachedLevel2 = false,
                ReachedLevel3 = false, EpochStartedOn = new DateOnly(2026, 8, 27), CrossedEpochChange = true, LikelyShort = false,
                Source = DataSource.Fixture
            },
            new CohortChannelTracking
            {
                CohortChannelId = channelId, StartedAt = T0, Source = DataSource.Fixture, UploadsChecksSucceeded = 4,
                UploadsChecksFailed = 2, LastSuccessfulCheckAt = T0.AddDays(4), LastUploadsCheckOn = Day0.AddDays(4),
                WindowClosedAt = T0.AddDays(62), ConsecutiveMisses = 1, LastMissAt = T0.AddDays(3),
                AbsentSince = T0.AddDays(3), LastChannelCheckOn = Day0.AddDays(3)
            });
    }

    private static void AddRows(ApplicationDbContext db, Rows rows)
    {
        db.CohortVideoMetadata.Add(rows.Metadata);
        db.CohortVideoFlags.Add(rows.Flags);
        db.CohortVideoText.Add(rows.Text);
        db.CohortVideoSnapshots.Add(rows.Snapshot);
        db.CohortVideoOutcomes.Add(rows.Outcome);
        db.CohortChannelTracking.Add(rows.Tracking);
    }

    private async Task AssertRoundTripAsync(CohortVideo video, Rows rows)
    {
        await using var db = fixture.CreateContext();
        Assert.Equivalent(video, await db.CohortVideos.AsNoTracking().SingleAsync(v => v.Id == video.Id), strict: true);
        Assert.Equivalent(rows.Metadata, await db.CohortVideoMetadata.AsNoTracking().SingleAsync(m => m.CohortVideoId == video.Id), strict: true);
        Assert.Equivalent(rows.Flags, await db.CohortVideoFlags.AsNoTracking().SingleAsync(f => f.CohortVideoId == video.Id), strict: true);
        Assert.Equivalent(rows.Text, await db.CohortVideoText.AsNoTracking().SingleAsync(t => t.CohortVideoId == video.Id), strict: true);
        Assert.Equivalent(rows.Snapshot, await db.CohortVideoSnapshots.AsNoTracking().SingleAsync(s => s.CohortVideoId == video.Id), strict: true);
        Assert.Equivalent(rows.Outcome, await db.CohortVideoOutcomes.AsNoTracking().SingleAsync(o => o.CohortVideoId == video.Id), strict: true);
        Assert.Equivalent(rows.Tracking, await db.CohortChannelTracking.AsNoTracking().SingleAsync(t => t.CohortChannelId == rows.Tracking.CohortChannelId), strict: true);
    }
}
