using Microsoft.EntityFrameworkCore;
using Npgsql;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Tests.Data;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Check constraints, unique indexes and database cascades only exist on Postgres (InMemory ignores
// them), so these run on Testcontainers. Requires Docker. Every row is unique per test because the
// class shares one database.
public class FormatPredictorPersistenceTests(ChannelAnalyticsDbFixture fixture)
    : IClassFixture<ChannelAnalyticsDbFixture>
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N");

    private static FormatDefinition Format() => new()
    {
        Key = Unique("fmt-"), Name = "Format", Description = "d", SearchQueries = ["q"], CreatedAt = T0
    };

    private static CohortChannel Channel(Guid formatId, string channelId, DataSource source) => new()
    {
        ChannelId = channelId, StratumFormatId = formatId, FirstFoundAt = T0, Source = source
    };

    private async Task<FormatDefinition> SeedFormatAsync()
    {
        await using var db = fixture.CreateContext();
        var format = Format();
        db.FormatDefinitions.Add(format);
        await db.SaveChangesAsync();
        return format;
    }

    private async Task<DiscoveryRun> SeedRunAsync(Guid formatId)
    {
        await using var db = fixture.CreateContext();
        var run = new DiscoveryRun { FormatDefinitionId = formatId, Query = "q", RanAt = T0, Source = DataSource.Fixture };
        db.DiscoveryRuns.Add(run);
        await db.SaveChangesAsync();
        return run;
    }

    private static async Task<string?> SaveSqlStateAsync(ApplicationDbContext db)
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        return Assert.IsType<PostgresException>(ex.InnerException).SqlState;
    }

    [Theory]
    [InlineData("UCrealLooking")]
    [InlineData("FIXTUREXabc")]
    public async Task CheckConstraint_FixtureSourceWithRealLookingId_Rejected(string idStem)
    {
        var format = await SeedFormatAsync();
        var run = await SeedRunAsync(format.Id);

        await using (var db = fixture.CreateContext())
        {
            db.CohortChannels.Add(Channel(format.Id, Unique(idStem), DataSource.Fixture));
            Assert.Equal(PostgresErrorCodes.CheckViolation, await SaveSqlStateAsync(db));
        }

        await using (var db = fixture.CreateContext())
        {
            db.DiscoveryHits.Add(new DiscoveryHit
            {
                DiscoveryRunId = run.Id, Rank = 1, VideoId = "v", ChannelId = Unique(idStem),
                FoundAt = T0, Source = DataSource.Fixture
            });
            Assert.Equal(PostgresErrorCodes.CheckViolation, await SaveSqlStateAsync(db));
        }
    }

    [Fact]
    public async Task CheckConstraint_FixturePrefixOrLiveSource_Accepted()
    {
        var format = await SeedFormatAsync();
        var run = await SeedRunAsync(format.Id);

        await using var db = fixture.CreateContext();
        db.CohortChannels.Add(Channel(format.Id, Unique("FIXTURE_"), DataSource.Fixture));
        db.CohortChannels.Add(Channel(format.Id, Unique("UC"), DataSource.YouTubeApi));
        db.DiscoveryHits.Add(new DiscoveryHit
        {
            DiscoveryRunId = run.Id, Rank = 1, VideoId = "v", ChannelId = Unique("FIXTURE_"),
            FoundAt = T0, Source = DataSource.Fixture
        });
        db.DiscoveryHits.Add(new DiscoveryHit
        {
            DiscoveryRunId = run.Id, Rank = 2, VideoId = "v", ChannelId = Unique("UC"),
            FoundAt = T0, Source = DataSource.YouTubeApi
        });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task UniqueIndex_SnapshotPerChannelPerDay_RejectsDuplicate()
    {
        var format = await SeedFormatAsync();
        var channel = Channel(format.Id, Unique("FIXTURE_"), DataSource.Fixture);
        var day = new DateOnly(2026, 12, 1);
        await using (var db = fixture.CreateContext())
        {
            db.CohortChannels.Add(channel);
            db.CohortChannelSnapshots.Add(Snapshot(channel.Id, day));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            db.CohortChannelSnapshots.Add(Snapshot(channel.Id, day));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, await SaveSqlStateAsync(db));
        }

        await using (var db = fixture.CreateContext())
        {
            db.CohortChannelSnapshots.Add(Snapshot(channel.Id, day.AddDays(1)));
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task DeleteChannel_CascadesToMetadataSnapshotsDecisions()
    {
        var format = await SeedFormatAsync();
        var doomed = Channel(format.Id, Unique("FIXTURE_"), DataSource.Fixture);
        var kept = Channel(format.Id, Unique("FIXTURE_"), DataSource.Fixture);
        await using (var db = fixture.CreateContext())
        {
            foreach (var c in new[] { doomed, kept })
            {
                db.CohortChannels.Add(c);
                db.CohortChannelMetadata.Add(new CohortChannelMetadata
                {
                    CohortChannelId = c.Id, UploadsPlaylistId = "FIXTURE_UU", RefreshedAt = T0, Source = DataSource.Fixture
                });
                db.CohortChannelSnapshots.Add(Snapshot(c.Id, new DateOnly(2026, 12, 1)));
                db.CohortChannelSnapshots.Add(Snapshot(c.Id, new DateOnly(2026, 12, 2)));
                db.EnrolmentDecisions.Add(Decision(c.Id));
                db.EnrolmentDecisions.Add(Decision(c.Id));
            }
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            await db.CohortChannels.Where(c => c.Id == doomed.Id).ExecuteDeleteAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(0, await db.CohortChannelMetadata.CountAsync(m => m.CohortChannelId == doomed.Id));
            Assert.Equal(0, await db.CohortChannelSnapshots.CountAsync(s => s.CohortChannelId == doomed.Id));
            Assert.Equal(0, await db.EnrolmentDecisions.CountAsync(d => d.CohortChannelId == doomed.Id));
            Assert.Equal(1, await db.CohortChannelMetadata.CountAsync(m => m.CohortChannelId == kept.Id));
            Assert.Equal(2, await db.CohortChannelSnapshots.CountAsync(s => s.CohortChannelId == kept.Id));
            Assert.Equal(2, await db.EnrolmentDecisions.CountAsync(d => d.CohortChannelId == kept.Id));
        }
    }

    [Fact]
    public async Task DeleteRun_CascadesToHits()
    {
        var format = await SeedFormatAsync();
        var doomed = await SeedRunAsync(format.Id);
        var kept = await SeedRunAsync(format.Id);
        await using (var db = fixture.CreateContext())
        {
            foreach (var r in new[] { doomed, kept })
            {
                db.DiscoveryHits.Add(new DiscoveryHit
                {
                    DiscoveryRunId = r.Id, Rank = 1, VideoId = "v", ChannelId = Unique("FIXTURE_"),
                    FoundAt = T0, Source = DataSource.Fixture
                });
            }
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            await db.DiscoveryRuns.Where(r => r.Id == doomed.Id).ExecuteDeleteAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(0, await db.DiscoveryHits.CountAsync(h => h.DiscoveryRunId == doomed.Id));
            Assert.Equal(1, await db.DiscoveryHits.CountAsync(h => h.DiscoveryRunId == kept.Id));
        }
    }

    [Fact]
    public async Task DeleteFormatDefinition_WithCohortChannels_Restricted()
    {
        var format = await SeedFormatAsync();
        var channel = Channel(format.Id, Unique("FIXTURE_"), DataSource.Fixture);
        await using (var db = fixture.CreateContext())
        {
            db.CohortChannels.Add(channel);
            await db.SaveChangesAsync();
        }
        var run = await SeedRunAsync(format.Id);

        await using (var db = fixture.CreateContext())
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(
                () => db.FormatDefinitions.Where(f => f.Id == format.Id).ExecuteDeleteAsync());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
        }

        await using (var db = fixture.CreateContext())
        {
            db.FormatDefinitions.Remove(await db.FormatDefinitions.SingleAsync(f => f.Id == format.Id));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await SaveSqlStateAsync(db));
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.True(await db.FormatDefinitions.AnyAsync(f => f.Id == format.Id));
            Assert.True(await db.CohortChannels.AnyAsync(c => c.Id == channel.Id));
            Assert.True(await db.DiscoveryRuns.AnyAsync(r => r.Id == run.Id));
        }
    }

    [Fact]
    public async Task JsonbColumns_RoundTrip()
    {
        var format = new FormatDefinition
        {
            Key = Unique("fmt-"), Name = "n", Description = "d", SearchQueries = ["a", "b c", "d"], CreatedAt = T0
        };
        var channel = Channel(format.Id, Unique("FIXTURE_"), DataSource.Fixture);
        EnrolmentReasonResult[] reasons =
        [
            new(EnrolmentRule.Subscribers, RuleResult.Passed),
            new(EnrolmentRule.Age, RuleResult.Failed),
            new(EnrolmentRule.StratumCapacity, RuleResult.NotEvaluated),
        ];
        var decision = new EnrolmentDecision
        {
            CohortChannelId = channel.Id, DecidedAt = T0, Outcome = EnrolmentOutcome.Rejected,
            Reasons = reasons, RulesVersion = "v1", Source = DataSource.Fixture
        };
        var full = new RetentionRun
        {
            StartedAt = T0,
            DeletedByTable = new Dictionary<string, int> { ["CohortChannels"] = 3, ["DiscoveryHits"] = 7 },
            FailedTables = ["A", "B"]
        };
        var clean = new RetentionRun { StartedAt = T0 };
        await using (var db = fixture.CreateContext())
        {
            db.AddRange(format, channel, decision, full, clean);
            await db.SaveChangesAsync();
        }

        await using var read = fixture.CreateContext();
        Assert.Equal(["a", "b c", "d"], (await read.FormatDefinitions.SingleAsync(f => f.Id == format.Id)).SearchQueries);
        Assert.Equal(reasons, (await read.EnrolmentDecisions.SingleAsync(d => d.Id == decision.Id)).Reasons);
        var readFull = await read.RetentionRuns.SingleAsync(r => r.Id == full.Id);
        Assert.Equal(full.DeletedByTable.OrderBy(kv => kv.Key), readFull.DeletedByTable.OrderBy(kv => kv.Key));
        Assert.Equal(["A", "B"], readFull.FailedTables);
        var readClean = await read.RetentionRuns.SingleAsync(r => r.Id == clean.Id);
        Assert.Empty(readClean.DeletedByTable);
        Assert.Empty(readClean.FailedTables);
    }

    private static CohortChannelSnapshot Snapshot(Guid channelId, DateOnly day) => new()
    {
        CohortChannelId = channelId, CapturedOn = day, Subscribers = 10, VideoCount = 3,
        CapturedAt = T0, Source = DataSource.Fixture
    };

    private static EnrolmentDecision Decision(Guid channelId) => new()
    {
        CohortChannelId = channelId, DecidedAt = T0, Outcome = EnrolmentOutcome.Rejected,
        RulesVersion = "v1", Source = DataSource.Fixture
    };
}
