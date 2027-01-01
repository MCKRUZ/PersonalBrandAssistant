using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using PBA.Application.Common;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.Ideas;
using PBA.Application.Features.Ideas.Commands;
using PBA.Application.Features.Ideas.Queries;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.Radar;
using Testcontainers.PostgreSql;
using Xunit;

namespace PBA.Infrastructure.Tests.Data;

// Needs real Postgres: the backfill is SQL, and the InMemory provider checks neither unique indexes nor
// whether a query translates. Own container, because it starts from the previous schema.
public class IdeaSightingsMigrationTests
{
    private const string PreviousMigration = "20261226133310_AddFormatPredictorOwner";
    private const string Link = "https://x.test/known";

    [Fact]
    public async Task UpgradeOfExistingData_ThenPollHearAndBrief_WorkOnPostgres()
    {
        await using var container = new PostgreSqlBuilder("pgvector/pgvector:pg16").Build();
        await container.StartAsync();
        var builder = new NpgsqlDataSourceBuilder(container.GetConnectionString());
        builder.EnableDynamicJson();
        builder.UseVector();
        await using var dataSource = builder.Build();
        ApplicationDbContext NewDb() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(dataSource, o => o.UseVector()).Options);

        var feedId = Guid.NewGuid();
        var seenAt = new DateTimeOffset(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);
        await using (var db = NewDb())
        {
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            await SeedOldRowsAsync(db, feedId, seenAt);
            await db.Database.MigrateAsync();
        }

        await AssertBackfilledAsync(NewDb, feedId, seenAt);
        await AssertRepeatAddsNothingAsync(NewDb, feedId);
        await AssertSecondSightingByOneReporterIsRefusedAsync(NewDb);
        await AssertOldVersionCanStillInsertAsync(NewDb);
        await AssertHeardStoryStaysOutOfTheBriefAsync(NewDb);
    }

    // Two ideas share a key on purpose: older data does, and it must not break recording.
    private static async Task SeedOldRowsAsync(ApplicationDbContext db, Guid feedId, DateTimeOffset seenAt)
    {
        var key = DeduplicationKeyGenerator.Generate(Link, "Known");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "IdeaSources" ("Id","Name","Type","Category","IsMicrosoftSource","PollIntervalMinutes","IsEnabled","ConsecutiveFailures")
            VALUES ({feedId}, 'Feed', 0, 'AI', false, 30, true, 0);
            INSERT INTO "Ideas" ("Id","Title","Url","SourceName","IdeaSourceId","Status","Tags","DetectedAt","DeduplicationKey","EmbeddedAt")
            VALUES (gen_random_uuid(), 'Known', {Link}, 'Feed', {feedId}, 0, '[]', {seenAt.AddHours(-30)}, {key}, {seenAt}),
                   (gen_random_uuid(), 'Known', {Link}, 'Feed', {feedId}, 0, '[]', {seenAt.AddHours(-20)}, {key}, {seenAt}),
                   (gen_random_uuid(), 'By hand', NULL, 'Manual', NULL, 0, '[]', {seenAt}, 'hand', NULL);
            """);
    }

    private static async Task AssertBackfilledAsync(Func<ApplicationDbContext> newDb, Guid feedId, DateTimeOffset seenAt)
    {
        await using var db = newDb();
        var sightings = await db.IdeaSightings.ToListAsync();
        Assert.Equal(3, sightings.Count);
        Assert.All(sightings, s => Assert.Equal(seenAt, s.SeenAt));
        Assert.Equal(StoryReporter.FromSender(null).Key, sightings.Single(s => s.IdeaSourceId == null).ReporterKey);

        var feed = await db.IdeaSources.SingleAsync(s => s.Id == feedId);
        Assert.Equal(2, sightings.Count(s => s.ReporterKey == StoryReporter.FromFeed(feed).Key));
    }

    private static async Task AssertRepeatAddsNothingAsync(Func<ApplicationDbContext> newDb, Guid feedId)
    {
        await using var db = newDb();
        var feed = await db.IdeaSources.SingleAsync(s => s.Id == feedId);
        var published = new DateTimeOffset(2026, 3, 1, 3, 0, 0, TimeSpan.FromHours(-4));
        ReportedStory[] stories = [new("Known", null, Link, null, "AI", published)];

        var fromFeed = await StoryRecorder.RecordAsync(db, StoryReporter.FromFeed(feed), stories, DateTimeOffset.UtcNow, default);
        await db.SaveChangesAsync();
        Assert.Empty(fromFeed);
        Assert.Equal(3, await db.IdeaSightings.CountAsync());

        // A publish date with an offset must not fail the save; Postgres accepts only UTC here.
        await StoryRecorder.RecordAsync(db, StoryReporter.FromSender("other"), stories, DateTimeOffset.UtcNow, default);
        await db.SaveChangesAsync();
        Assert.Equal(4, await db.IdeaSightings.CountAsync());
    }

    private static async Task AssertSecondSightingByOneReporterIsRefusedAsync(Func<ApplicationDbContext> newDb)
    {
        await using var db = newDb();
        var existing = await db.IdeaSightings.AsNoTracking().FirstAsync();
        db.IdeaSightings.Add(new IdeaSighting
        {
            IdeaId = existing.IdeaId, ReporterKey = existing.ReporterKey, ReporterName = "x"
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // Rolling the app back keeps the new schema, so the previous version's inserts must still be accepted.
    private static async Task AssertOldVersionCanStillInsertAsync(Func<ApplicationDbContext> newDb)
    {
        await using var db = newDb();
        var rows = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Ideas" ("Id","Title","SourceName","Status","Tags","DetectedAt","DeduplicationKey")
            VALUES (gen_random_uuid(), 'Old version', 'Feed', 0, '[]', now(), 'old-version');
            """);
        Assert.Equal(1, rows);
    }

    private static async Task AssertHeardStoryStaysOutOfTheBriefAsync(Func<ApplicationDbContext> newDb)
    {
        var now = DateTimeOffset.UtcNow;
        Idea Scored(string title, float[] embedding, double hoursOld) => new()
        {
            Title = title, SourceName = "S", DeduplicationKey = title, DetectedAt = now.AddHours(-hoursOld),
            Embedding = embedding, EmbeddedAt = now, Score = 9, ScoredAt = now
        };
        float[] Direction(int axis) => Enumerable.Range(0, 1536).Select(i => i == axis ? 1f : 0f).ToArray();

        var heard = Scored("heard", Direction(0), 60);
        var late = Scored("late", Direction(1), 50);
        await using (var db = newDb())
        {
            await db.Ideas.Where(i => i.Embedding == null).ExecuteDeleteAsync();
            db.Ideas.AddRange(heard, late);
            await db.SaveChangesAsync();
        }
        await DedupAsync(newDb);

        var copy = Scored("copy of heard", Direction(0), 1);
        await using (var db = newDb())
        {
            await new MarkIdeasHeard.Handler(db).Handle(new MarkIdeasHeard.Command([heard.Id]), default);
            db.Ideas.Add(copy);
            await db.SaveChangesAsync();
        }
        await BriefAsync(newDb, now); // merges the copy itself: no sweep has run since it arrived

        await using var check = newDb();
        Assert.Equal(late.Id, (await check.DigestItems.SingleAsync()).IdeaId);
        var detail = await new GetIdea.Handler(check).Handle(new GetIdea.Query(late.Id), default);
        Assert.True(detail.IsSuccess);
    }

    private static async Task DedupAsync(Func<ApplicationDbContext> newDb)
    {
        await using var db = newDb();
        await Merger(db).MergePendingAsync(default);
    }

    private static async Task BriefAsync(Func<ApplicationDbContext> newDb, DateTimeOffset now)
    {
        await using var db = newDb();
        var writer = new Mock<IDigestWriter>();
        writer.Setup(w => w.WriteAsync(It.IsAny<IReadOnlyList<DigestInput>>(), It.IsAny<DigestKind>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DigestCopy("Brief", "Intro", []));
        await new DigestService(Scopes(db, writer.Object, Mock.Of<IDeliveryDispatcher>()),
            Options.Create(new DigestOptions()), NullLogger<DigestService>.Instance).GenerateDigestAsync(now, default);
    }

    private static StoryMerger Merger(ApplicationDbContext db) => new(
        db, Options.Create(new ClusteringOptions()),
        Mock.Of<IOptionsMonitor<RankingOptions>>(m => m.CurrentValue == new RankingOptions()),
        NullLogger<StoryMerger>.Instance);

    private static IServiceScopeFactory Scopes(
        ApplicationDbContext db, IDigestWriter writer, IDeliveryDispatcher dispatcher)
    {
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(ApplicationDbContext))).Returns(db);
        provider.Setup(p => p.GetService(typeof(StoryMerger))).Returns(Merger(db));
        provider.Setup(p => p.GetService(typeof(IDigestWriter))).Returns(writer);
        provider.Setup(p => p.GetService(typeof(IDeliveryDispatcher))).Returns(dispatcher);
        var scope = Mock.Of<IServiceScope>(s => s.ServiceProvider == provider.Object);
        return Mock.Of<IServiceScopeFactory>(f => f.CreateScope() == scope);
    }
}
