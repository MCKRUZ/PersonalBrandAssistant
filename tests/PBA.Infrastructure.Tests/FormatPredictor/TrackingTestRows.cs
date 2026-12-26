using Microsoft.EntityFrameworkCore;
using Npgsql;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Row builders for the slice 3 tracking tables, with every non-nullable column set. Used by the Postgres
// persistence and cascade tests; every ID is unique because a test class shares one database.
internal static class TrackingTestRows
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Day0 = new(2026, 12, 1);

    public static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N");

    public static async Task<Guid> SeedFormatAsync(ApplicationDbContext db)
    {
        var format = new FormatDefinition
        {
            Key = Unique("fmt-"), Name = "Format", Description = "d", SearchQueries = ["q"], CreatedAt = T0
        };
        db.FormatDefinitions.Add(format);
        await db.SaveChangesAsync();
        return format.Id;
    }

    public static CohortChannel Channel(Guid formatId, DataSource source = DataSource.Fixture) => new()
    {
        ChannelId = Unique(source == DataSource.Fixture ? "FIXTURE_" : "UC"),
        StratumFormatId = formatId, FirstFoundAt = T0, Source = source, Status = CohortStatus.Enrolled, EnrolledAt = T0
    };

    public static CohortVideo Video(Guid channelId, string? videoId = null, DataSource source = DataSource.Fixture) => new()
    {
        VideoId = videoId ?? Unique("FIXTURE_v"), CohortChannelId = channelId, FirstSeenAt = T0,
        SettleBy = T0.AddDays(16), EarlySettleBy = T0.AddDays(9), Status = VideoTrackingStatus.Tracking, Source = source
    };

    public static CohortVideoMetadata Metadata(Guid videoId) => new()
    {
        CohortVideoId = videoId, PublishedAt = T0, DurationSeconds = 600, RefreshedAt = T0, Source = DataSource.Fixture
    };

    public static CohortVideoFlags Flags(Guid videoId) => new()
    {
        CohortVideoId = videoId, MadeForKids = false, CategoryId = "27", RefreshedAt = T0, Source = DataSource.Fixture
    };

    public static CohortVideoText Text(Guid videoId) => new()
    {
        CohortVideoId = videoId, Title = "A title", RefreshedAt = T0, Source = DataSource.Fixture
    };

    public static CohortVideoSnapshot Snapshot(Guid videoId, DateOnly day) => new()
    {
        CohortVideoId = videoId, CapturedOn = day, Views = 10, CapturedAt = T0, Source = DataSource.Fixture
    };

    public static CohortVideoOutcome Outcome(Guid videoId, int day, ReadingStatus status = ReadingStatus.OnTime)
    {
        var read = status != ReadingStatus.Missing;
        return new CohortVideoOutcome
        {
            CohortVideoId = videoId, Day = day, SettledAt = T0, DueAt = T0.AddDays(day), Status = status,
            AgeHours = read ? day * 24 : null, Level1 = 1_000, Level2 = 10_000, Level3 = 100_000,
            ReachedLevel1 = read ? true : null, ReachedLevel2 = read ? false : null, ReachedLevel3 = read ? false : null,
            Source = DataSource.Fixture
        };
    }

    public static CohortChannelTracking Tracking(Guid channelId) => new()
    {
        CohortChannelId = channelId, StartedAt = T0, Source = DataSource.Fixture
    };

    /// <summary>Adds a full tree for one channel: tracking row plus two videos, each with every child row.</summary>
    public static (CohortChannel Channel, CohortVideo[] Videos) AddChannelTree(ApplicationDbContext db, Guid formatId)
    {
        var channel = Channel(formatId);
        db.CohortChannels.Add(channel);
        db.CohortChannelTracking.Add(Tracking(channel.Id));
        var videos = new[] { Video(channel.Id), Video(channel.Id) };
        foreach (var video in videos)
        {
            AddVideoTree(db, video);
        }
        return (channel, videos);
    }

    public static void AddVideoTree(ApplicationDbContext db, CohortVideo video)
    {
        db.CohortVideos.Add(video);
        db.CohortVideoMetadata.Add(Metadata(video.Id));
        db.CohortVideoFlags.Add(Flags(video.Id));
        db.CohortVideoText.Add(Text(video.Id));
        db.CohortVideoSnapshots.Add(Snapshot(video.Id, Day0));
        db.CohortVideoSnapshots.Add(Snapshot(video.Id, Day0.AddDays(1)));
        db.CohortVideoOutcomes.Add(Outcome(video.Id, 7));
        db.CohortVideoOutcomes.Add(Outcome(video.Id, 14, ReadingStatus.Missing));
    }

    public static async Task<string?> SaveSqlStateAsync(ApplicationDbContext db)
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        return Assert.IsType<PostgresException>(ex.InnerException).SqlState;
    }
}
