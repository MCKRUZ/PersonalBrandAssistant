using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The only way to get other channels' data is the one factory-built, metered source. These tests prove
// the container cannot hand out an unwrapped source, wherever a stray registration might come from.
public class FormatPredictorCompositionTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 19, 0, 0, TimeSpan.Zero);

    internal static IConfiguration Configuration(Dictionary<string, string?>? values = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(values ?? []).Build();

    [Fact]
    public async Task Composition_FixtureSource_ResolvesMeteredFixture()
    {
        var factory = new InMemoryContextFactory();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new TestClock(Now));
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"));
        services.AddSingleton<IDbContextFactory<ApplicationDbContext>>(factory);
        services.AddFormatPredictorDependencies(Configuration());
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();

        var source = scope.ServiceProvider.GetRequiredService<IPublicChannelDataSource>();
        var result = await source.GetChannelsAsync([], default);

        var metered = Assert.IsType<MeteredPublicChannelDataSource>(source);
        Assert.IsType<FixturePublicChannelDataSource>(metered.Inner);
        Assert.Equal(DataSource.Fixture, source.Source);
        Assert.True(result.IsSuccess);
        await using var db = factory.CreateDbContext();
        var row = Assert.Single(db.QuotaLedgerEntries);
        Assert.Equal((QuotaBucket.Shared, QuotaCallOutcome.Succeeded, DataSource.Fixture), (row.Bucket, row.Outcome, row.Source));
    }

    // The data source is built per pass, so a pacer it owned would forget the last minute every pass.
    [Fact]
    public async Task Composition_PacerIsOneSingleton_SharedByEveryPassScope()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new TestClock(Now));
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"));
        services.AddSingleton<IDbContextFactory<ApplicationDbContext>>(new InMemoryContextFactory());
        services.AddFormatPredictorDependencies(Configuration(new() { ["FormatPredictor:Source"] = "Fixture" }));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();

        Assert.Same(first.ServiceProvider.GetRequiredService<PerMinutePacer>(),
            second.ServiceProvider.GetRequiredService<PerMinutePacer>());
        foreach (var scope in new[] { first, second })
        {
            var metered = Assert.IsType<MeteredPublicChannelDataSource>(
                scope.ServiceProvider.GetRequiredService<IPublicChannelDataSource>());
            Assert.IsType<FixturePublicChannelDataSource>(metered.Inner);
        }

        var pacer = Assert.Single(services, d => d.ServiceType == typeof(PerMinutePacer));
        Assert.Equal(ServiceLifetime.Singleton, pacer.Lifetime);
    }

    [Fact]
    public void Composition_NoUnwrappedLiveSourceRegistered()
    {
        var services = new ServiceCollection();
        services.AddInfrastructureDependencies(Configuration(new()
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=pba_unit_test",
        }));

        var seam = Assert.Single(services, d => d.ServiceType == typeof(IPublicChannelDataSource));
        Assert.Equal(ServiceLifetime.Scoped, seam.Lifetime);
        Assert.NotNull(seam.ImplementationFactory);
        Assert.Null(seam.ImplementationType);
        Assert.Null(seam.ImplementationInstance);

        Assert.DoesNotContain(services, d => !d.IsKeyedService
            && ((d.ImplementationType is { } t && typeof(IPublicChannelDataSource).IsAssignableFrom(t))
                || d.ImplementationInstance is IPublicChannelDataSource));
        Assert.DoesNotContain(services, d => d.IsKeyedService
            && ((d.KeyedImplementationType is { } t && typeof(IPublicChannelDataSource).IsAssignableFrom(t))
                || d.KeyedImplementationInstance is IPublicChannelDataSource));
        Assert.Single(services, d => d.ServiceType == typeof(IValidateOptions<FormatPredictorOptions>));
        var guard = Assert.Single(services, d => d.ServiceType == typeof(IQuotaGuard));
        Assert.Equal(ServiceLifetime.Singleton, guard.Lifetime);
    }

    // The fixture world must answer the queries discovery actually sends, or fixture mode finds nothing.
    [Fact]
    public void Composition_FixtureWorld_QueriesComeFromFormatSeed()
    {
        var services = new ServiceCollection();
        services.AddInfrastructureDependencies(Configuration(new()
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=pba_unit_test",
        }));
        using var provider = services.BuildServiceProvider();

        var world = provider.GetRequiredService<SyntheticWorld>();

        var seedQueries = new JsonFormatDefinitionSource().Load().SelectMany(f => f.SearchQueries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var used = world.Channels.SelectMany(c => c.Queries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(used);
        Assert.Subset(seedQueries, used);
        Assert.Equal(10 * seedQueries.Count, world.Channels.Count);
    }
}
