using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// "Can't delete, don't collect": the collector refuses unless retention completed recently and cleanly.
public class RetentionHealthTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryContextFactory _factory = new();

    private async Task<PBA.Application.Features.FormatPredictor.Retention.RetentionHealthVerdict> CheckAsync(params RetentionRun[] runs)
    {
        await using (var seed = _factory.CreateDbContext())
        {
            seed.RetentionRuns.AddRange(runs);
            await seed.SaveChangesAsync();
        }

        await using var db = _factory.CreateDbContext();
        return await new RetentionHealth(db, new TestClock(Now)).CheckAsync(default);
    }

    [Fact]
    public async Task RetentionHealth_NoRunYet_Unhealthy()
    {
        var verdict = await CheckAsync();

        Assert.False(verdict.IsHealthy);
        Assert.Contains("no completed retention run", verdict.Reason);
        Assert.Null(verdict.LastCompletedRun);
    }

    [Fact]
    public async Task RetentionHealth_StaleRun_Unhealthy()
    {
        var verdict = await CheckAsync(RetentionTestData.CompletedRun(Now - TimeSpan.FromHours(26) - TimeSpan.FromMinutes(1)));

        Assert.False(verdict.IsHealthy);
        Assert.Contains("26.0 hours old", verdict.Reason);
    }

    [Fact]
    public async Task RetentionHealth_Exactly26Hours_Healthy()
    {
        Assert.True((await CheckAsync(RetentionTestData.CompletedRun(Now - TimeSpan.FromHours(26)))).IsHealthy);
    }

    [Fact]
    public async Task RetentionHealth_StaleOrFailedLastRun_CollectorRefuses()
    {
        var failed = RetentionTestData.CompletedRun(Now.AddHours(-1));
        failed.FailedTables = ["X", "Y"];

        var verdict = await CheckAsync(failed);

        Assert.False(verdict.IsHealthy);
        Assert.Contains("X, Y", verdict.Reason);
    }

    [Fact]
    public async Task RetentionHealth_FreshCleanRun_Healthy()
    {
        var verdict = await CheckAsync(RetentionTestData.CompletedRun(Now.AddHours(-1)));

        Assert.True(verdict.IsHealthy);
        Assert.Null(verdict.Reason);
    }

    [Fact]
    public async Task RetentionHealth_IncompleteNewerRun_IgnoredInFavourOfCompleted()
    {
        var incomplete = new RetentionRun { StartedAt = Now.AddMinutes(-5) };
        var stale = RetentionTestData.CompletedRun(Now.AddHours(-30));

        var verdict = await CheckAsync(incomplete, stale);

        Assert.False(verdict.IsHealthy);
        Assert.Equal(stale.Id, verdict.LastCompletedRun!.Id);
    }

    [Fact]
    public async Task RetentionHealth_SkippedApprovalDeletes_StillHealthy()
    {
        var verdict = await CheckAsync(RetentionTestData.CompletedRun(Now.AddHours(-1), skipped: true));

        Assert.True(verdict.IsHealthy);
        Assert.True(verdict.LastCompletedRun!.ApprovalDependentDeletesSkipped);
    }
}
