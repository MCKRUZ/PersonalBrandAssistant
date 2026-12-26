using Microsoft.EntityFrameworkCore;
using Npgsql;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestRows;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The tracking tables' rules live in Postgres (InMemory ignores them): fixture rows can't carry real-looking
// IDs, a video is tracked once, each day's result is written once, and a Missing result never carries a
// reading. Requires Docker.
public class FormatPredictorTrackingPersistenceTests(ChannelAnalyticsDbFixture fixture)
    : IClassFixture<ChannelAnalyticsDbFixture>
{
    private async Task<CohortChannel> SeedChannelAsync(DataSource source = DataSource.Fixture)
    {
        await using var db = fixture.CreateContext();
        var channel = Channel(await SeedFormatAsync(db), source);
        db.CohortChannels.Add(channel);
        await db.SaveChangesAsync();
        return channel;
    }

    private async Task<CohortVideo> SeedVideoAsync()
    {
        var channel = await SeedChannelAsync();
        await using var db = fixture.CreateContext();
        var video = Video(channel.Id);
        db.CohortVideos.Add(video);
        await db.SaveChangesAsync();
        return video;
    }

    [Theory]
    [InlineData("dQw4realLooking")]
    [InlineData("FIXTUREXabc")]
    public async Task CheckConstraint_FixtureVideoWithRealLookingId_Rejected(string stem)
    {
        var channel = await SeedChannelAsync();
        await using var db = fixture.CreateContext();
        db.CohortVideos.Add(Video(channel.Id, Unique(stem)));

        Assert.Equal(PostgresErrorCodes.CheckViolation, await SaveSqlStateAsync(db));
    }

    [Fact]
    public async Task CheckConstraint_FixtureVideoPrefixOrLiveSource_Accepted()
    {
        var channel = await SeedChannelAsync();
        await using var db = fixture.CreateContext();
        db.CohortVideos.Add(Video(channel.Id, Unique("FIXTURE_v")));
        db.CohortVideos.Add(Video(channel.Id, Unique("dQw4"), DataSource.YouTubeApi));

        Assert.Equal(2, await db.SaveChangesAsync());
    }

    [Fact]
    public async Task UniqueIndex_VideoId_RejectsDuplicateAcrossChannels()
    {
        var first = await SeedChannelAsync();
        var second = await SeedChannelAsync();
        var videoId = Unique("FIXTURE_v");
        await using (var db = fixture.CreateContext())
        {
            db.CohortVideos.Add(Video(first.Id, videoId));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            db.CohortVideos.Add(Video(second.Id, videoId));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, await SaveSqlStateAsync(db));
        }
    }

    [Fact]
    public async Task ForeignKey_VideoForMissingChannel_Rejected()
    {
        await using var db = fixture.CreateContext();
        db.CohortVideos.Add(Video(Guid.NewGuid()));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await SaveSqlStateAsync(db));
    }

    [Fact]
    public async Task UniqueIndex_VideoSnapshotPerVideoPerDay_RejectsDuplicate()
    {
        var video = await SeedVideoAsync();
        var other = await SeedVideoAsync();
        await using (var db = fixture.CreateContext())
        {
            db.CohortVideoSnapshots.Add(Snapshot(video.Id, Day0));
            db.CohortVideoSnapshots.Add(Snapshot(video.Id, Day0.AddDays(1)));
            db.CohortVideoSnapshots.Add(Snapshot(other.Id, Day0));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            db.CohortVideoSnapshots.Add(Snapshot(video.Id, Day0));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, await SaveSqlStateAsync(db));
        }
    }

    [Fact]
    public async Task PrimaryKey_OutcomePerVideoPerDay_RejectsDuplicate()
    {
        var video = await SeedVideoAsync();
        await using (var db = fixture.CreateContext())
        {
            db.CohortVideoOutcomes.Add(Outcome(video.Id, 7));
            db.CohortVideoOutcomes.Add(Outcome(video.Id, 14));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            db.CohortVideoOutcomes.Add(Outcome(video.Id, 14, ReadingStatus.Missing));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, await SaveSqlStateAsync(db));
        }
    }

    [Theory]
    [InlineData("Metadata")]
    [InlineData("Flags")]
    [InlineData("Text")]
    [InlineData("Tracking")]
    public async Task PrimaryKey_OneToOneTables_RejectSecondRow(string table)
    {
        var video = await SeedVideoAsync();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using var db = fixture.CreateContext();
            _ = table switch
            {
                "Metadata" => db.CohortVideoMetadata.Add(Metadata(video.Id)).Entity as object,
                "Flags" => db.CohortVideoFlags.Add(Flags(video.Id)).Entity,
                "Text" => db.CohortVideoText.Add(Text(video.Id)).Entity,
                _ => db.CohortChannelTracking.Add(Tracking(video.CohortChannelId)).Entity,
            };
            if (attempt == 0)
                await db.SaveChangesAsync();
            else
                Assert.Equal(PostgresErrorCodes.UniqueViolation, await SaveSqlStateAsync(db));
        }
    }

    public static TheoryData<string, ReadingStatus, double?, bool?, bool?> InvalidShapes => new()
    {
        { "missing with age", ReadingStatus.Missing, 340, null, null },
        { "missing with a level flag", ReadingStatus.Missing, null, true, null },
        { "on time without age", ReadingStatus.OnTime, null, true, true },
        { "late without a level flag", ReadingStatus.Late, 360, true, null },
    };

    [Theory]
    [MemberData(nameof(InvalidShapes))]
    public async Task CheckConstraint_OutcomeReadingShape_EnforcedBothWays(
        string name, ReadingStatus status, double? age, bool? level2, bool? level3)
    {
        var video = await SeedVideoAsync();
        await using var db = fixture.CreateContext();
        var read = status != ReadingStatus.Missing;
        db.CohortVideoOutcomes.Add(new CohortVideoOutcome
        {
            CohortVideoId = video.Id, Day = 14, SettledAt = T0, DueAt = T0.AddDays(14), Status = status,
            AgeHours = age, Level1 = 1_000, Level2 = 10_000, Level3 = 100_000,
            ReachedLevel1 = read ? true : null, ReachedLevel2 = level2, ReachedLevel3 = level3,
            Source = DataSource.Fixture
        });

        Assert.True(PostgresErrorCodes.CheckViolation == await SaveSqlStateAsync(db), name);
    }

    [Fact]
    public async Task CheckConstraint_OutcomeValidShapes_Accepted()
    {
        var video = await SeedVideoAsync();
        await using var db = fixture.CreateContext();
        db.CohortVideoOutcomes.Add(Outcome(video.Id, 7, ReadingStatus.Missing));
        db.CohortVideoOutcomes.Add(Outcome(video.Id, 14));

        Assert.Equal(2, await db.SaveChangesAsync());
    }
}
