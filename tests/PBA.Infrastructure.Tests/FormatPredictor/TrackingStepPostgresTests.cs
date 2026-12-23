using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Tracking's and the sweep's queries (joins, IQueryable Contains, Any and Max subqueries, record projections)
// are otherwise proven only on InMemory. One full pass of each over a small world on real Postgres. Requires Docker.
public class TrackingStepPostgresTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>
{
    private readonly TestClock _clock = new(Start);
    private readonly TestOptionsMonitor<FormatPredictorOptions> _options = new(new FormatPredictorOptions
    {
        Enabled = true, DerivedMetricsApproved = true, ApprovalReference = "TEST-APPROVAL",
    });

    [Fact]
    public async Task TrackingThenSweep_OnPostgres_WritesSnapshotsOutcomesAndRefreshes()
    {
        var reading = Video("pgreading", Start.AddDays(-14).AddHours(1));
        var settled = Video("pgsettled", Start.AddDays(-17));
        var stale = Video("pgstale", Start.AddDays(-40));
        var fresh = Video("pgnew", Start.AddDays(-1));
        var world = World(Channel("pg", reading, settled, stale, fresh));
        var channelId = await SeedAsync(world, reading, settled, stale);
        var source = new RecordingPublicChannelDataSource(new FixturePublicChannelDataSource(world, _clock));

        await using (var db = fixture.CreateContext())
        {
            var t = new TrackingStep(db, source, new VideoSettler(db), new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance),
                _options, _clock, NullLogger<TrackingStep>.Instance);
            var tracked = await t.RunAsync(default);
            Assert.Equal(1, tracked.Readings);
            Assert.Equal(1, tracked.VideosRegistered);
            Assert.True(tracked.OutcomesWritten >= 2, $"outcomes {tracked.OutcomesWritten}");
        }

        ExistenceSweepRunResult swept;
        await using (var db = fixture.CreateContext())
        {
            swept = await new ExistenceSweepStep(db, source, new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance),
                _options, _clock, NullLogger<ExistenceSweepStep>.Instance).RunAsync(default);
        }

        Assert.Equal(1, swept.VideosRefreshed);
        Assert.Equal(1, swept.DetailsRefreshed);
        Assert.Equal(1, swept.ChannelsSeen);
        await using var check = fixture.CreateContext();
        var videos = await check.CohortVideos.AsNoTracking().Where(v => v.CohortChannelId == channelId).ToListAsync();
        var ids = videos.ToDictionary(v => v.VideoId, v => v.Id);
        var snapshots = await check.CohortVideoSnapshots.AsNoTracking().Where(s => ids.Values.Contains(s.CohortVideoId)).ToListAsync();
        Assert.Contains(snapshots, s => s.CohortVideoId == ids[reading.VideoId]);
        Assert.Contains(snapshots, s => s.CohortVideoId == ids[stale.VideoId] && s.CapturedAt == Start);
        Assert.True(await check.CohortVideoOutcomes.AnyAsync(o => o.CohortVideoId == ids[settled.VideoId]));
        Assert.True(await check.CohortVideoFlags.AnyAsync(f => f.CohortVideoId == ids[fresh.VideoId]));
        Assert.Equal(Start, (await check.CohortVideoFlags.SingleAsync(f => f.CohortVideoId == ids[stale.VideoId])).RefreshedAt);
        Assert.Equal(Start, (await check.CohortChannels.SingleAsync(c => c.Id == channelId)).LastConfirmedAt);
        await AssertStatusReadsOnPostgresAsync(snapshots.Count);
    }

    // The status report's tracking queries (Any subqueries, nullable comparisons) are otherwise proven only on
    // InMemory. Run the real handler over the rows the two passes just wrote.
    private async Task AssertStatusReadsOnPostgresAsync(int snapshotCount)
    {
        await using var db = fixture.CreateContext();
        var handler = new GetFormatPredictorStatus.Handler(db, new FormatPredictorSettingsReader(_options, _clock),
            new RetentionHealth(db, _clock));

        var result = await handler.Handle(new GetFormatPredictorStatus.Query(), CancellationToken.None);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        var tracking = result.Value!.Tracking;
        Assert.Equal(4, tracking.Videos.Tracking + tracking.Videos.Finished);
        Assert.True(tracking.Outcomes.Sum(o => o.Count) >= 2, string.Join(", ", tracking.Outcomes));
        Assert.True(snapshotCount >= 2);
        Assert.Equal(0, tracking.ExistenceBacklog.VideoFlags);
        Assert.Equal(0, tracking.ExistenceBacklog.ChannelConfirmation);
    }

    // An enrolled channel 26 days unconfirmed; a tracked video due its day-14 reading, a tracked video past its
    // deadlines (settled Missing), and a finished video with every clock 26 days old.
    private async Task<Guid> SeedAsync(SyntheticWorld world, SyntheticVideo reading, SyntheticVideo settled, SyntheticVideo stale)
    {
        var t = _options.CurrentValue.Tracking.ToThresholds();
        var old = Start.AddDays(-26);
        await using var db = fixture.CreateContext();
        var formatId = await TrackingTestRows.SeedFormatAsync(db);
        var synthetic = world.Channels.Single();
        var channel = new CohortChannel
        {
            ChannelId = synthetic.ChannelId, StratumFormatId = formatId, FirstFoundAt = Start.AddDays(-45),
            Status = CohortStatus.Enrolled, EnrolledAt = Start.AddDays(-44), LastConfirmedAt = old, Source = DataSource.Fixture,
        };
        db.CohortChannels.Add(channel);
        db.CohortChannelMetadata.Add(new CohortChannelMetadata
        {
            CohortChannelId = channel.Id, AccountCreatedAt = synthetic.AccountCreatedAt,
            UploadsPlaylistId = synthetic.UploadsPlaylistId, RefreshedAt = old, Source = DataSource.Fixture,
        });
        foreach (var (v, status) in new[] { (reading, VideoTrackingStatus.Tracking), (settled, VideoTrackingStatus.Tracking),
            (stale, VideoTrackingStatus.Finished) })
        {
            var row = new CohortVideo
            {
                VideoId = v.VideoId, CohortChannelId = channel.Id, FirstSeenAt = v.PublishedAt, Status = status,
                LastConfirmedAt = status == VideoTrackingStatus.Finished ? old : null, Source = DataSource.Fixture,
            };
            VideoSettler.ApplyDeadlines(row, v.PublishedAt, t);
            db.CohortVideos.Add(row);
            db.CohortVideoFlags.Add(new CohortVideoFlags
            {
                CohortVideoId = row.Id, CategoryId = "22", RefreshedAt = status == VideoTrackingStatus.Finished ? old : Start.AddDays(-2),
                Source = DataSource.Fixture,
            });
            db.CohortVideoText.Add(new CohortVideoText { CohortVideoId = row.Id, Title = "t", RefreshedAt = Start.AddDays(-2), Source = DataSource.Fixture });
        }

        await db.SaveChangesAsync();
        return channel.Id;
    }
}
