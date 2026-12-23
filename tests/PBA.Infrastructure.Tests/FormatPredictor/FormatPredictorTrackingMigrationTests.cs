using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using PBA.Infrastructure.Data;
using Testcontainers.PostgreSql;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Own container: migrating down would corrupt a shared schema. Rolling back the tracking migration must
// drop only its seven tables and leave slice 1's storage untouched.
public class FormatPredictorTrackingMigrationTests
{
    private const string PreviousMigration = "20261222165524_AddFormatPredictor";

    private static readonly string[] TrackingTables =
    [
        "CohortVideos", "CohortVideoMetadata", "CohortVideoFlags", "CohortVideoText", "CohortVideoSnapshots",
        "CohortVideoOutcomes", "CohortChannelTracking"
    ];

    private static readonly string[] TrackingConstraints =
        ["CK_CohortVideos_FixtureIdPrefix", "CK_CohortVideoOutcomes_MissingHasNoReading"];

    private static readonly string[] SliceOneTables =
    [
        "FormatDefinitions", "DiscoveryRuns", "DiscoveryHits", "CohortChannels", "EnrolmentDecisions",
        "CohortChannelMetadata", "CohortChannelSnapshots", "QuotaLedgerEntries", "RetentionRuns"
    ];

    private static readonly string[] SliceOneConstraints =
        ["CK_CohortChannels_FixtureIdPrefix", "CK_DiscoveryHits_FixtureIdPrefix"];

    [Fact]
    public async Task TrackingMigration_AppliesAndRollsBack()
    {
        await using var container = new PostgreSqlBuilder("pgvector/pgvector:pg16").Build();
        await container.StartAsync();
        var builder = new NpgsqlDataSourceBuilder(container.GetConnectionString());
        builder.EnableDynamicJson();
        builder.UseVector();
        await using var dataSource = builder.Build();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(dataSource, o => o.UseVector())
            .Options;

        await using (var db = new ApplicationDbContext(options))
        {
            await db.Database.MigrateAsync();
        }

        await using (var conn = dataSource.CreateConnection())
        {
            await conn.OpenAsync();
            await AssertTablesAsync(conn, TrackingTables, exist: true);
            await AssertConstraintsAsync(conn, TrackingConstraints, exist: true);
        }

        await using (var db = new ApplicationDbContext(options))
        {
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        await using (var conn = dataSource.CreateConnection())
        {
            await conn.OpenAsync();
            await AssertTablesAsync(conn, TrackingTables, exist: false);
            await AssertConstraintsAsync(conn, TrackingConstraints, exist: false);
            await AssertTablesAsync(conn, SliceOneTables, exist: true);
            await AssertConstraintsAsync(conn, SliceOneConstraints, exist: true);
        }
    }

    private static async Task AssertTablesAsync(NpgsqlConnection conn, string[] tables, bool exist)
    {
        foreach (var table in tables)
        {
            var found = await ScalarBoolAsync(conn, $"SELECT to_regclass('public.\"{table}\"') IS NOT NULL");
            Assert.True(found == exist, $"{table} exists = {found}, expected {exist}");
        }
    }

    private static async Task AssertConstraintsAsync(NpgsqlConnection conn, string[] constraints, bool exist)
    {
        foreach (var constraint in constraints)
        {
            var found = await ScalarBoolAsync(conn,
                $"SELECT EXISTS(SELECT 1 FROM pg_constraint WHERE conname = '{constraint}')");
            Assert.True(found == exist, $"{constraint} exists = {found}, expected {exist}");
        }
    }

    private static async Task<bool> ScalarBoolAsync(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }
}
