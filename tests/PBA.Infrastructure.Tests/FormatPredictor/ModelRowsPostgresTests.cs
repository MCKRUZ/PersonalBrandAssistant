using Microsoft.EntityFrameworkCore;
using Npgsql;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.RetentionTestData;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Slice 7 plan 4.2 on real Postgres: the six model tables are never edited (the EF check and the trigger both refuse
// it), deletes still cascade with a channel or a freeze, and a prediction's time comes from the database clock.
public class ModelRowsPostgresTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateContext();
        await TruncateAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record Rows(CohortChannel Channel, ModelFeatureSnapshot Snapshot, FormatModelFreeze Freeze,
        FormatModelVersion Version, FormatPrediction Prediction, FormatModelVerdict Verdict, FormatVerdictChannel Scored);

    private async Task<Rows> SeedAsync()
    {
        await using var db = fixture.CreateContext();
        var format = Format(At);
        var channel = Channel(format.Id, At, CohortStatus.Enrolled);
        var snapshot = new ModelFeatureSnapshot
        {
            CohortChannelId = channel.Id, Model = FormatModelKind.A, AsOfAt = At, WrittenAt = At, FeaturesJson = "{}",
            Source = DataSource.Fixture,
        };
        var freeze = new FormatModelFreeze
        {
            FrozenAt = At, OutcomeSettingsJson = "{}", OutcomeSettingsHash = new string('0', 64), RangeTail = 0.005,
            AcceptedLabellerVersions = ["v1"], FormatIds = [format.Id], SlotsPerFormat = 50, TestCloseBy = At.AddDays(280),
            GraceDays = 7, TrainingChannels = 600, Source = DataSource.Fixture,
        };
        var version = new FormatModelVersion
        {
            FreezeId = freeze.Id, Kind = FormatModelKind.A, Level = 10_000, FeatureSetVersion = "a-1", ModelJson = "{}",
            CreatedAt = At, Source = DataSource.Fixture,
        };
        var prediction = new FormatPrediction
        {
            VersionId = version.Id, CohortChannelId = channel.Id, SnapshotId = snapshot.Id, Probability = 0.1,
            Source = DataSource.Fixture,
        };
        var verdict = new FormatModelVerdict
        {
            FreezeId = freeze.Id, TestClosedAt = At, ScoredAt = At, FiguresJson = "{}", OutcomeSettingsHash = new string('0', 64),
            Source = DataSource.Fixture,
        };
        var scored = new FormatVerdictChannel
        {
            VerdictId = verdict.Id, CohortChannelId = channel.Id, Succeeded = true, ScoredAt = At, Source = DataSource.Fixture,
        };
        db.AddRange(format, channel, snapshot, freeze, version, prediction, verdict, scored);
        await db.SaveChangesAsync();
        return new Rows(channel, snapshot, freeze, version, prediction, verdict, scored);
    }

    public static TheoryData<string> Tables => new()
    {
        "ModelFeatureSnapshots", "FormatModelFreezes", "FormatModelVersions", "FormatPredictions", "FormatModelVerdicts",
        "FormatVerdictChannels",
    };

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task Update_OnAModelTable_IsRejectedByTheDatabase(string table)
    {
        await SeedAsync();
        await using var db = fixture.CreateContext();

        // The table name comes from the fixed list above, never from input.
        var sql = "UPDATE \"" + table + "\" SET \"Source\" = \"Source\"";
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));

        Assert.Contains("never edited", error.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveChanges_WithAModifiedModelRow_IsRefusedBeforeTheDatabase()
    {
        var rows = await SeedAsync();
        await using var db = fixture.CreateContext();
        var loaded = new object[]
        {
            await db.ModelFeatureSnapshots.SingleAsync(), await db.FormatModelFreezes.SingleAsync(),
            await db.FormatModelVersions.SingleAsync(), await db.FormatPredictions.SingleAsync(),
            await db.FormatModelVerdicts.SingleAsync(), await db.FormatVerdictChannels.SingleAsync(),
        };

        foreach (var row in loaded)
        {
            db.Entry(row).Property("Source").IsModified = true;
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("never edited", error.Message, StringComparison.Ordinal);
            db.Entry(row).State = EntityState.Unchanged;
        }
        Assert.Equal(rows.Prediction.Id, (await db.FormatPredictions.AsNoTracking().SingleAsync()).Id);
    }

    [Fact]
    public async Task Prediction_TakesItsTimeFromTheDatabaseClock()
    {
        await SeedAsync();
        await using var db = fixture.CreateContext();

        var prediction = await db.FormatPredictions.AsNoTracking().SingleAsync();

        Assert.True(prediction.PredictedAt > DateTimeOffset.UtcNow.AddMinutes(-10));
    }

    [Fact]
    public async Task DeletingAChannel_CascadesToItsSnapshotsPredictionsAndScoredRows()
    {
        var rows = await SeedAsync();
        await using var db = fixture.CreateContext();

        await db.CohortChannels.Where(c => c.Id == rows.Channel.Id).ExecuteDeleteAsync();

        Assert.Equal(0, await db.ModelFeatureSnapshots.CountAsync());
        Assert.Equal(0, await db.FormatPredictions.CountAsync());
        Assert.Equal(0, await db.FormatVerdictChannels.CountAsync());
        Assert.Equal(1, await db.FormatModelVerdicts.CountAsync());
    }

    [Fact]
    public async Task DeletingAFreeze_CascadesToItsVersionsPredictionsAndVerdict()
    {
        var rows = await SeedAsync();
        await using var db = fixture.CreateContext();

        await db.FormatModelFreezes.Where(f => f.Id == rows.Freeze.Id).ExecuteDeleteAsync();

        Assert.Equal(0, await db.FormatModelVersions.CountAsync());
        Assert.Equal(0, await db.FormatPredictions.CountAsync());
        Assert.Equal(0, await db.FormatModelVerdicts.CountAsync());
        Assert.Equal(0, await db.FormatVerdictChannels.CountAsync());
        Assert.Equal(1, await db.ModelFeatureSnapshots.CountAsync());
    }

    [Fact]
    public async Task SecondFreeze_ForTheSameSource_IsRejected()
    {
        var rows = await SeedAsync();
        await using var db = fixture.CreateContext();
        db.Add(new FormatModelFreeze
        {
            FrozenAt = At, OutcomeSettingsJson = "{}", OutcomeSettingsHash = new string('0', 64), RangeTail = 0.005,
            TestCloseBy = At, Source = rows.Freeze.Source,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
