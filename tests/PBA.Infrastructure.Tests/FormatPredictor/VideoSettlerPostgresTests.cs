using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestRows;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The settler's rows against the real constraints: a Missing row carries no reading and a read row carries
// all of it, and the (video, day) key means a second run, in a fresh context, writes nothing. Requires Docker.
public class VideoSettlerPostgresTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>
{
    private static readonly TrackingThresholds T = new FormatPredictorTrackingOptions().ToThresholds();

    // TrackingTestRows.Video's deadlines put its publish basis at T0.
    private static readonly DateTimeOffset AfterBothDeadlines = T0.AddDays(16);

    private async Task<CohortVideo[]> SeedVideosAsync(int count)
    {
        await using var db = fixture.CreateContext();
        var channel = Channel(await SeedFormatAsync(db));
        db.CohortChannels.Add(channel);
        var videos = Enumerable.Range(0, count).Select(_ => Video(channel.Id)).ToArray();
        db.CohortVideos.AddRange(videos);
        await db.SaveChangesAsync();
        return videos;
    }

    private static ViewReading At(TimeSpan age, long views = 5_000) => new(T0 + age, views);

    [Fact]
    public async Task Settle_OnTimeLateMissing_AllSatisfyCheckConstraint()
    {
        var ids = (await SeedVideosAsync(3)).Select(v => v.Id).ToArray();
        ViewReading[][] readings =
        [
            [At(TimeSpan.FromHours(7 * 24 + 3)), At(TimeSpan.FromHours(14 * 24 + 3))],
            [At(TimeSpan.FromHours(15 * 24 + 2))],
            [],
        ];

        await using (var db = fixture.CreateContext())
        {
            var settler = new VideoSettler(db);
            for (var i = 0; i < ids.Length; i++)
            {
                var video = await db.CohortVideos.SingleAsync(v => v.Id == ids[i]);
                await settler.SettleAsync(video, readings[i], T, AfterBothDeadlines, default);
            }

            Assert.Equal(6 + 3, await db.SaveChangesAsync());
        }

        await using var check = fixture.CreateContext();
        var day14 = await check.CohortVideoOutcomes.AsNoTracking()
            .Where(o => ids.Contains(o.CohortVideoId) && o.Day == 14).ToListAsync();
        Assert.Equal([ReadingStatus.OnTime, ReadingStatus.Late, ReadingStatus.Missing],
            ids.Select(id => day14.Single(o => o.CohortVideoId == id).Status));
    }

    [Fact]
    public async Task Settle_TwoContextsSameDay_OneRow()
    {
        var id = (await SeedVideosAsync(1))[0].Id;

        var added = new List<int>();
        for (var run = 0; run < 2; run++)
        {
            await using var db = fixture.CreateContext();
            var video = await db.CohortVideos.SingleAsync(v => v.Id == id);
            added.Add(await new VideoSettler(db).SettleAsync(video, [], T, AfterBothDeadlines, default));
            await db.SaveChangesAsync();
        }

        Assert.Equal([2, 0], added);
        await using var check = fixture.CreateContext();
        Assert.Equal([7, 14], await check.CohortVideoOutcomes.AsNoTracking()
            .Where(o => o.CohortVideoId == id).Select(o => o.Day).OrderBy(d => d).ToListAsync());
    }
}
