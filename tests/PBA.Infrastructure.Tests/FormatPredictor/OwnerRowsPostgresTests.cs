using Microsoft.EntityFrameworkCore;
using Npgsql;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.RetentionTestData;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Slice 8 plan, sections 3 and 5, on real Postgres: owner predictions, their scores and notes are never edited (the EF
// check and the trigger both refuse it), take their times from the database clock and go with their channel; an owner
// fixture row must carry a FIXTURE_ ID, as a study fixture row must.
public class OwnerRowsPostgresTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateContext();
        await TruncateAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static OwnerPrediction Prediction(Guid channelId, OwnerPredictionKind kind = OwnerPredictionKind.B1,
        Guid? versionId = null, bool counts = true) => new()
    {
        CohortChannelId = channelId, Kind = kind, ModelVersionId = versionId, Level = 10_000, Probability = 0.2,
        Low = 0.1, High = 0.3, Channels = 40, Successes = counts ? 8 : null, Failures = counts ? 32 : null,
        OutcomeSettingsJson = "{}",
        OutcomeSettingsHash = new string('0', 64), InputsJson = "{}", Source = DataSource.OwnerFixture,
    };

    private async Task<(CohortChannel Channel, OwnerPrediction Prediction)> SeedAsync()
    {
        await using var db = fixture.CreateContext();
        var format = Format(At);
        var channel = Channel(format.Id, At, CohortStatus.Enrolled, source: DataSource.OwnerFixture);
        var prediction = Prediction(channel.Id);
        var score = new OwnerPredictionScore
        {
            OwnerPredictionId = prediction.Id, Ending = OwnerEnding.Failure, Reached = false, Brier = 0.04,
            WorstCaseBrier = 0.04, ViewCountEpochsJson = "[]", Source = DataSource.OwnerFixture,
        };
        var note = new OwnerChannelNote { CohortChannelId = channel.Id, Text = "Switched format.", Source = DataSource.OwnerFixture };
        db.AddRange(format, channel, prediction, score, note);
        await db.SaveChangesAsync();
        return (channel, prediction);
    }

    public static TheoryData<string> Tables => new() { "OwnerPredictions", "OwnerPredictionScores", "OwnerChannelNotes" };

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task Update_OnAnOwnerTable_IsRejectedByTheDatabase(string table)
    {
        await SeedAsync();
        await using var db = fixture.CreateContext();

        // The table name comes from the fixed list above, never from input.
        var sql = "UPDATE \"" + table + "\" SET \"Source\" = \"Source\"";
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));

        Assert.Contains("never edited", error.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveChanges_WithAModifiedOwnerRow_IsRefusedBeforeTheDatabase()
    {
        await SeedAsync();
        await using var db = fixture.CreateContext();
        var loaded = new object[]
        {
            await db.OwnerPredictions.SingleAsync(), await db.OwnerPredictionScores.SingleAsync(),
            await db.OwnerChannelNotes.SingleAsync(),
        };

        foreach (var row in loaded)
        {
            db.Entry(row).Property("Source").IsModified = true;
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("never edited", error.Message, StringComparison.Ordinal);
            db.Entry(row).State = EntityState.Unchanged;
        }
    }

    [Fact]
    public async Task OwnerRows_TakeTheirTimesFromTheDatabaseClock()
    {
        await SeedAsync();
        await using var db = fixture.CreateContext();
        var floor = DateTimeOffset.UtcNow.AddMinutes(-10);

        Assert.True((await db.OwnerPredictions.AsNoTracking().SingleAsync()).PredictedAt > floor);
        Assert.True((await db.OwnerPredictionScores.AsNoTracking().SingleAsync()).ScoredAt > floor);
        Assert.True((await db.OwnerChannelNotes.AsNoTracking().SingleAsync()).WrittenAt > floor);
    }

    [Fact]
    public async Task DeletingTheChannel_CascadesToItsPredictionsScoresAndNotes()
    {
        var (channel, _) = await SeedAsync();
        await using var db = fixture.CreateContext();

        await db.CohortChannels.Where(c => c.Id == channel.Id).ExecuteDeleteAsync();

        Assert.Equal(0, await db.OwnerPredictions.CountAsync());
        Assert.Equal(0, await db.OwnerPredictionScores.CountAsync());
        Assert.Equal(0, await db.OwnerChannelNotes.CountAsync());
    }

    [Fact]
    public async Task OwnerFixtureChannel_WithoutTheFixturePrefix_IsRejectedByTheDatabase()
    {
        await using var db = fixture.CreateContext();
        var format = Format(At);
        db.AddRange(format, new CohortChannel
        {
            ChannelId = "UCnotafixture", StratumFormatId = format.Id, Status = CohortStatus.Enrolled, FirstFoundAt = At,
            Source = DataSource.OwnerFixture,
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Contains("CK_CohortChannels_FixtureIdPrefix", error.InnerException?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModelAPrediction_WithoutItsVersion_IsRejectedByTheDatabase()
    {
        var (channel, _) = await SeedAsync();
        await using var db = fixture.CreateContext();
        db.Add(Prediction(channel.Id, OwnerPredictionKind.A, counts: false));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Contains("CK_OwnerPredictions_VersionOnlyForModelA", error.InnerException?.Message, StringComparison.Ordinal);
    }

    // Model A stores no success split, so a Model A row with one, or a baseline row without one, would be a false record.
    [Theory]
    [InlineData(OwnerPredictionKind.A, true)]
    [InlineData(OwnerPredictionKind.B1, false)]
    public async Task Prediction_WithCountsThatDontFitItsKind_IsRejectedByTheDatabase(OwnerPredictionKind kind, bool counts)
    {
        var (channel, _) = await SeedAsync();
        await using var db = fixture.CreateContext();
        db.Add(Prediction(channel.Id, kind, kind == OwnerPredictionKind.A ? Guid.NewGuid() : null, counts));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Contains("CK_OwnerPredictions_CountsOnlyForBaselines", error.InnerException?.Message, StringComparison.Ordinal);
    }
}
