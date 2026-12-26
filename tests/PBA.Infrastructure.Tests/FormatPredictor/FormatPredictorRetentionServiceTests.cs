using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.RetentionTestData;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The hosted loop is what makes retention happen without anyone remembering to run it. It must run with the
// feature switched off, catch up in one pass after downtime, and survive a failed pass.
public class FormatPredictorRetentionServiceTests(ChannelAnalyticsDbFixture fixture)
    : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateContext();
        await TruncateAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private ServiceProvider BuildProvider(TimeProvider clock, IOptionsMonitor<FormatPredictorOptions> options)
    {
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddSingleton(options);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddScoped(_ => fixture.CreateContext());
        services.AddScoped<RetentionSweeper>();
        return services.BuildServiceProvider();
    }

    private async Task<List<RetentionRun>> CompletedRunsAsync()
    {
        await using var db = fixture.CreateContext();
        return await db.Set<RetentionRun>().AsNoTracking().Where(r => r.CompletedAt != null).ToListAsync();
    }

    [Fact]
    public async Task RetentionService_RunsAtStartup_AndWhenFeatureDisabled()
    {
        var options = new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions { Enabled = false });
        await using var provider = BuildProvider(TimeProvider.System, options);
        var service = new FormatPredictorRetentionService(provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System, NullLogger<FormatPredictorRetentionService>.Instance);

        await service.StartAsync(CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while ((await CompletedRunsAsync()).Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
        }

        await service.StopAsync(CancellationToken.None);

        Assert.Single(await CompletedRunsAsync());
    }

    [Fact]
    public async Task RetentionService_AfterDowntime_FirstRunCatchesUp()
    {
        var format = Format(T0.AddDays(-500));
        var channel = Channel(format.Id, T0.AddDays(-28));
        var run = SearchRun(format.Id, T0.AddDays(-28));
        await using (var seed = fixture.CreateContext())
        {
            seed.AddRange(format, channel, Snapshot(channel, T0.AddDays(-28)), Metadata(channel, T0.AddDays(-28)),
                Decision(channel, T0.AddDays(-28)), run, Hit(run, T0.AddDays(-28)), Ledger(T0.AddDays(-398)));
            await seed.SaveChangesAsync();
        }

        var clock = new TestClock(T0.AddDays(3));
        await using var provider = BuildProvider(clock, Options());
        var service = new FormatPredictorRetentionService(provider.GetRequiredService<IServiceScopeFactory>(),
            clock, NullLogger<FormatPredictorRetentionService>.Instance);

        await service.RunPassAsync(CancellationToken.None);

        await using var db = fixture.CreateContext();
        Assert.Empty(await db.Set<CohortChannel>().ToListAsync());
        Assert.Empty(await db.Set<CohortChannelSnapshot>().ToListAsync());
        Assert.Empty(await db.Set<CohortChannelMetadata>().ToListAsync());
        Assert.Empty(await db.Set<EnrolmentDecision>().ToListAsync());
        Assert.Empty(await db.Set<DiscoveryRun>().ToListAsync());
        Assert.Empty(await db.Set<DiscoveryHit>().ToListAsync());
        Assert.Empty(await db.Set<QuotaLedgerEntry>().ToListAsync());
        Assert.Single(await db.Set<FormatDefinition>().ToListAsync());
    }

    [Fact]
    public async Task RetentionService_SweeperThrows_LoopContinues()
    {
        var clock = new TestClock(T0);
        await using var provider = BuildProvider(clock, Options());
        var realFactory = provider.GetRequiredService<IServiceScopeFactory>();

        var brokenProvider = new Mock<IServiceProvider>();
        brokenProvider.Setup(p => p.GetService(It.IsAny<Type>()))
            .Throws(new InvalidOperationException("sweeper could not be built"));
        var brokenScope = new Mock<IServiceScope>();
        brokenScope.SetupGet(s => s.ServiceProvider).Returns(brokenProvider.Object);
        var factory = new Mock<IServiceScopeFactory>();
        factory.SetupSequence(f => f.CreateScope())
            .Returns(brokenScope.Object)
            .Returns(() => realFactory.CreateScope());

        var logger = new ListLogger<FormatPredictorRetentionService>();
        var service = new FormatPredictorRetentionService(factory.Object, clock, logger);

        await service.RunPassAsync(CancellationToken.None);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException);
        Assert.Empty(await CompletedRunsAsync());

        await service.RunPassAsync(CancellationToken.None);
        Assert.Single(await CompletedRunsAsync());
    }
}
