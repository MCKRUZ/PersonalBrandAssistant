using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The guard is what keeps the predictor inside its own share of the YouTube project's quota.
// Every outcome must count, a refusal must write nothing, and a closed bucket must survive a restart.
public class QuotaGuardTests
{
    private static readonly DateTimeOffset Noon = new(2026, 7, 15, 19, 0, 0, TimeSpan.Zero); // 12:00 PDT

    private readonly InMemoryContextFactory _factory = new();
    private readonly TestClock _clock = new(Noon);

    private QuotaGuard Guard(int shared = 4000, int search = 90) =>
        new(_factory, new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions
        {
            Quota = new FormatPredictorQuotaOptions { SharedDailyUnits = shared, SearchDailyCalls = search },
        }), _clock);

    private void Seed(QuotaBucket bucket, int units, QuotaCallOutcome outcome,
        DataSource source = DataSource.Fixture, DateOnly? day = null)
    {
        using var db = _factory.CreateDbContext();
        db.QuotaLedgerEntries.Add(new QuotaLedgerEntry
        {
            QuotaDay = day ?? QuotaDay.For(_clock.GetUtcNow()), Bucket = bucket, Method = "seed",
            Units = units, Source = source, Outcome = outcome, At = _clock.GetUtcNow(),
        });
        db.SaveChanges();
    }

    private List<QuotaLedgerEntry> Ledger()
    {
        using var db = _factory.CreateDbContext();
        return db.QuotaLedgerEntries.AsNoTracking().ToList();
    }

    [Fact]
    public async Task Reserve_UsedPlusCostEqualsCeiling_Allowed()
    {
        Seed(QuotaBucket.Shared, 4, QuotaCallOutcome.Succeeded);

        var result = await Guard(shared: 5).ReserveAsync(QuotaBucket.Shared, "channels.list", 1, DataSource.Fixture, default);

        Assert.True(result.IsSuccess);
        Assert.Equal(5, Ledger().Sum(r => r.Units));
        Assert.Equal(QuotaCallOutcome.Reserved, Ledger().Single(r => r.Id == result.Value).Outcome);
    }

    [Fact]
    public async Task Reserve_UsedPlusCostExceedsCeiling_RefusedAndNothingWritten()
    {
        Seed(QuotaBucket.Shared, 5, QuotaCallOutcome.Succeeded);

        var result = await Guard(shared: 5).ReserveAsync(QuotaBucket.Shared, "channels.list", 1, DataSource.Fixture, default);

        Assert.Equal(PublicChannelErrorCodes.QuotaRefused, PublicChannelErrorCodes.CodeOf(result));
        Assert.Single(Ledger());
    }

    [Fact]
    public async Task ReservedAndFailedRows_CountTowardCeiling()
    {
        Seed(QuotaBucket.Shared, 1, QuotaCallOutcome.Reserved);
        Seed(QuotaBucket.Shared, 1, QuotaCallOutcome.Failed);
        Seed(QuotaBucket.Shared, 1, QuotaCallOutcome.Succeeded);

        var result = await Guard(shared: 3).ReserveAsync(QuotaBucket.Shared, "channels.list", 1, DataSource.Fixture, default);

        Assert.Equal(PublicChannelErrorCodes.QuotaRefused, PublicChannelErrorCodes.CodeOf(result));
    }

    [Fact]
    public async Task ClosedBucket_SurvivesRestart()
    {
        Seed(QuotaBucket.Search, 1, QuotaCallOutcome.QuotaExceeded);

        var freshGuard = Guard();
        var search = await freshGuard.ReserveAsync(QuotaBucket.Search, "search.list", 1, DataSource.Fixture, default);
        var shared = await freshGuard.ReserveAsync(QuotaBucket.Shared, "channels.list", 1, DataSource.Fixture, default);

        Assert.Equal(PublicChannelErrorCodes.QuotaExceeded, PublicChannelErrorCodes.CodeOf(search));
        Assert.True(shared.IsSuccess);
    }

    [Theory]
    [InlineData("2026-07-15T23:59:00-07:00", "2026-07-16")]
    [InlineData("2026-01-15T23:59:00-08:00", "2026-01-16")]
    public async Task ClosedBucket_ReopensAtPacificMidnight_SummerAndWinter(string lastMinute, string nextDay)
    {
        _clock.SetUtcNow(DateTimeOffset.Parse(lastMinute, System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime());
        Seed(QuotaBucket.Search, 1, QuotaCallOutcome.QuotaExceeded);
        var guard = Guard();

        var before = await guard.ReserveAsync(QuotaBucket.Search, "search.list", 1, DataSource.Fixture, default);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var after = await guard.ReserveAsync(QuotaBucket.Search, "search.list", 1, DataSource.Fixture, default);

        Assert.Equal(PublicChannelErrorCodes.QuotaExceeded, PublicChannelErrorCodes.CodeOf(before));
        Assert.True(after.IsSuccess);
        var expected = DateOnly.Parse(nextDay, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, Ledger().Single(r => r.Id == after.Value).QuotaDay);
        Assert.Single(Ledger(), r => r.QuotaDay == expected);
    }

    [Fact]
    public async Task FixtureSpend_DoesNotCountAgainstLiveBudget()
    {
        Seed(QuotaBucket.Shared, 5, QuotaCallOutcome.Succeeded, DataSource.Fixture);
        var guard = Guard(shared: 5);

        var live = await guard.ReserveAsync(QuotaBucket.Shared, "channels.list", 1, DataSource.YouTubeApi, default);
        var fixture = await guard.ReserveAsync(QuotaBucket.Shared, "channels.list", 1, DataSource.Fixture, default);

        Assert.True(live.IsSuccess);
        Assert.Equal(PublicChannelErrorCodes.QuotaRefused, PublicChannelErrorCodes.CodeOf(fixture));
    }

    [Fact]
    public async Task ConcurrentReservations_NeverExceedCeiling()
    {
        var guard = Guard(shared: 20);

        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(() =>
            guard.ReserveAsync(QuotaBucket.Shared, "channels.list", 1, DataSource.Fixture, default))));

        Assert.Equal(20, results.Count(r => r.IsSuccess));
        Assert.Equal(80, results.Count(r => PublicChannelErrorCodes.CodeOf(r) == PublicChannelErrorCodes.QuotaRefused));
        Assert.Equal(20, Ledger().Count);
    }

    [Fact]
    public async Task Complete_ReservedOutcome_Throws()
    {
        var guard = Guard();
        var reserved = await guard.ReserveAsync(QuotaBucket.Shared, "channels.list", 1, DataSource.Fixture, default);

        await Assert.ThrowsAsync<ArgumentException>(() => guard.CompleteAsync(reserved.Value, QuotaCallOutcome.Reserved, default));
        await guard.CompleteAsync(reserved.Value, QuotaCallOutcome.Succeeded, default);
        Assert.Equal(QuotaCallOutcome.Succeeded, Ledger().Single().Outcome);
    }
}
