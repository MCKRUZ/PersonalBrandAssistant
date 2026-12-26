using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using PBA.Infrastructure.Data;
using Testcontainers.PostgreSql;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Own container: migrating down would corrupt a shared schema.
public class FormatPredictorMigrationTests
{
    private const string PreviousMigration = "20260826143532_WidenChannelSnapshotVideoTitle";

    private static readonly string[] Tables =
    [
        "FormatDefinitions", "DiscoveryRuns", "DiscoveryHits", "CohortChannels", "EnrolmentDecisions",
        "CohortChannelMetadata", "CohortChannelSnapshots", "QuotaLedgerEntries", "RetentionRuns"
    ];

    private static readonly string[] Constraints =
        ["CK_CohortChannels_FixtureIdPrefix", "CK_DiscoveryHits_FixtureIdPrefix"];

    [Fact]
    public async Task Migration_AppliesAndRollsBack()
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
            foreach (var table in Tables)
            {
                Assert.True(await TableExistsAsync(conn, table), $"{table} created");
            }
            foreach (var constraint in Constraints)
            {
                Assert.True(await ScalarBoolAsync(conn,
                    $"SELECT EXISTS(SELECT 1 FROM pg_constraint WHERE conname = '{constraint}')"), constraint);
            }
        }

        await using (var db = new ApplicationDbContext(options))
        {
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        await using (var conn = dataSource.CreateConnection())
        {
            await conn.OpenAsync();
            foreach (var table in Tables)
            {
                Assert.False(await TableExistsAsync(conn, table), $"{table} dropped");
            }
            Assert.True(await TableExistsAsync(conn, "ChannelMetricSnapshots"), "earlier table intact");
            Assert.True(await TableExistsAsync(conn, "Contents"), "earlier table intact");
        }
    }

    private static Task<bool> TableExistsAsync(NpgsqlConnection conn, string table) =>
        ScalarBoolAsync(conn, $"SELECT to_regclass('public.\"{table}\"') IS NOT NULL");

    private static async Task<bool> ScalarBoolAsync(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }
}
