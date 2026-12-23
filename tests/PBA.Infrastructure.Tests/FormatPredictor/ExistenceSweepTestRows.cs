using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Rows and a runner for the existence sweep tests, over one <see cref="TrackingTestHarness"/>: enrolled channels
/// and finished videos with each clock set on its own, and the step run directly on a fresh context per sweep.
/// </summary>
internal sealed class ExistenceSweepTestRows
{
    public static readonly DateTimeOffset Stale = Start.AddDays(-26);
    public static readonly DateTimeOffset Fresh = Start.AddDays(-1);

    public TrackingTestHarness H { get; } = new();

    public static SyntheticVideo V(string id, int durationSeconds = 600) =>
        Video(id, Start.AddDays(-40)) with { DurationSeconds = durationSeconds };

    public Task<ExistenceSweepRunResult> SweepAsync(IPublicChannelDataSource source) =>
        SweepAsync(source, H.Factory.CreateDbContext());

    public Task<ExistenceSweepRunResult> SweepAsync(IPublicChannelDataSource source, SaveChangesInterceptor interceptor) =>
        SweepAsync(source, H.Factory.CreateDbContext(b => b.AddInterceptors(interceptor)));

    private async Task<ExistenceSweepRunResult> SweepAsync(IPublicChannelDataSource source, ApplicationDbContext context)
    {
        await using var db = context;
        return await new ExistenceSweepStep(db, source, new ChannelVanishRule(db, NullLogger<ChannelVanishRule>.Instance),
            H.Options, H.Clock, NullLogger<ExistenceSweepStep>.Instance).RunAsync(default);
    }

    /// <summary>An enrolled channel (enrolled 50 days ago) with its confirmation and metadata clocks set.</summary>
    public CohortChannel Enrolled(SyntheticWorld world, string id, DateTimeOffset confirmed, DateTimeOffset metadataAt)
    {
        var channel = H.EnrolledChannel(world, $"FIXTURE_UC{id}", Start.AddDays(-50));
        H.Update(db => db.CohortChannels.Find(channel.Id)!, c => c.LastConfirmedAt = confirmed);
        H.Update(db => db.CohortChannelMetadata.Find(channel.Id)!, m => m.RefreshedAt = metadataAt);
        return channel;
    }

    /// <summary>A video of the channel (finished unless told otherwise); each optional row is seeded only when its
    /// clock is given.</summary>
    public CohortVideo Finished(CohortChannel channel, SyntheticVideo synthetic, DateTimeOffset? confirmed,
        DateTimeOffset? metadataAt, DateTimeOffset? flagsAt = null, DateTimeOffset? textAt = null,
        VideoTrackingStatus status = VideoTrackingStatus.Finished)
    {
        var video = new CohortVideo
        {
            VideoId = synthetic.VideoId, CohortChannelId = channel.Id, FirstSeenAt = Start.AddDays(-40), Status = status,
            LastConfirmedAt = confirmed, Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(video, synthetic.PublishedAt, H.T);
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

        H.Seed([.. rows]);
        return video;
    }
}
