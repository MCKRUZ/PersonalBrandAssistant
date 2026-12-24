using Microsoft.EntityFrameworkCore;
using Npgsql;
using PBA.Infrastructure.Data;
using Xunit;
using Xunit.Abstractions;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>Runs only when PBA_PLANTED_DB names a throwaway local database, so the normal suite skips it.</summary>
public sealed class PlantedDatabaseFactAttribute : FactAttribute
{
    public const string Variable = "PBA_PLANTED_DB";

    public PlantedDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
        {
            Skip = $"Set {Variable} to a throwaway local Postgres connection string to write the planted world.";
        }
    }
}

// Slice 5 plan 7.4: the owner sees the results page with data through screenshots of the planted world, loaded
// into a throwaway local Postgres that the API then reads. No demo mode is added to the app. The world starts on
// 28 Aug 2026, inside the epoch that began 27 Aug, so every result is due before today and no window crosses a
// view-count change. It refuses any database not named pba_planted_*, so it can never write into a real one.
public class PlantedScreenshotDatabase(ITestOutputHelper output)
{
    private static readonly DateTimeOffset ScreenshotStart = new(2026, 8, 28, 20, 0, 0, TimeSpan.Zero);

    [PlantedDatabaseFact]
    public async Task Write_PlantedWorld_IntoTheThrowawayDatabase()
    {
        var connection = Environment.GetEnvironmentVariable(PlantedDatabaseFactAttribute.Variable)!;
        var name = new NpgsqlConnectionStringBuilder(connection).Database ?? "";
        Assert.StartsWith("pba_planted", name, StringComparison.Ordinal);

        var builder = new NpgsqlDataSourceBuilder(connection);
        builder.EnableDynamicJson();
        builder.UseVector();
        await using var source = builder.Build();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(source, o => o.UseVector()).Options;
        await using (var db = new ApplicationDbContext(options))
        {
            await db.Database.MigrateAsync();
            await RetentionTestData.TruncateAsync(db);
        }

        var world = PlantedWorld.Generate(5501, new PlantedWinnerRun().Rates, ScreenshotStart);
        await using var h = await PlantedWorld.RunAsync(world, new PostgresContextFactory(options), start: ScreenshotStart);
        output.WriteLine($"wrote {h.All<PBA.Domain.Entities.FormatPredictor.CohortChannel>().Count} channels into {name}");
    }
}
