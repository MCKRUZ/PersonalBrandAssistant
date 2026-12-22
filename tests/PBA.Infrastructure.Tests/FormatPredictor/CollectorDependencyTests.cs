using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Only the collector may reach other channels' data from the background. These tests check that the
/// data source is taken only by its two wrappers and by collector steps, and that no hosted service other
/// than the collector takes the source or a step.
/// <para>BASIS limit: reflection sees constructor parameters only. A service-locator call inside another
/// hosted service's method body (for example scope.ServiceProvider.GetRequiredService&lt;IPublicChannelDataSource&gt;())
/// is invisible here, and hosted services registered by factory or instance expose no implementation type
/// to inspect. An IL-token scan of method bodies was considered and not built.</para>
/// </summary>
public class CollectorDependencyTests
{
    private static readonly Assembly[] ProductionAssemblies =
        [typeof(DiscoveryStep).Assembly, typeof(IPublicChannelDataSource).Assembly];

    private static readonly Type[] Wrappers =
        [typeof(MeteredPublicChannelDataSource), typeof(ApprovalGatedPublicChannelDataSource)];

    private static IEnumerable<Type> ParameterTypes(Type type) => type
        .GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        .SelectMany(c => c.GetParameters())
        .Select(p => p.ParameterType);

    private static bool TakesDataSource(Type type) => ParameterTypes(type).Contains(typeof(IPublicChannelDataSource));

    private static bool TakesCollectorDependency(Type type) => ParameterTypes(type).Any(p =>
        p == typeof(IPublicChannelDataSource)
        || p == typeof(IEnumerable<ICollectorStep>)
        || typeof(ICollectorStep).IsAssignableFrom(p));

    [Fact]
    public void Collector_IsOnlyHostedServiceDependingOnDataSource()
    {
        var takers = ProductionAssemblies.SelectMany(a => a.GetTypes()).Where(TakesDataSource).ToHashSet();
        HashSet<Type> expected = [.. Wrappers, typeof(DiscoveryStep), typeof(EnrolmentEvaluator)];
        Assert.Contains(typeof(DiscoveryStep), takers);
        Assert.Contains(typeof(EnrolmentEvaluator), takers);
        Assert.Equal(expected, takers);
        Assert.All(takers.Except(Wrappers), t => Assert.True(typeof(ICollectorStep).IsAssignableFrom(t), t.Name));

        var services = new ServiceCollection();
        services.AddInfrastructureDependencies(FormatPredictorCompositionTests.Configuration(new()
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=pba_unit_test",
        }));
        var hosted = services.Where(d => d.ServiceType == typeof(IHostedService)).ToList();
        Assert.Single(hosted, d => d.ImplementationType == typeof(FormatPredictorCollectorService));
        var offenders = hosted
            .Select(d => d.ImplementationType)
            .Where(t => t is not null && t != typeof(FormatPredictorCollectorService) && TakesCollectorDependency(t))
            .ToList();
        Assert.Empty(offenders);
        Assert.All(services.Where(d => d.ServiceType == typeof(ICollectorStep) || d.ServiceType == typeof(EnrolmentEvaluator)),
            d => Assert.Equal(ServiceLifetime.Scoped, d.Lifetime));
        Assert.Equal(2, services.Count(d => d.ServiceType == typeof(ICollectorStep)));
    }

    [Fact]
    public void Inspector_FlagsAHostedServiceTakingTheDataSource()
    {
        Assert.True(TakesDataSource(typeof(SampleOffendingService)));
        Assert.True(TakesCollectorDependency(typeof(SampleOffendingService)));
    }

    private sealed class SampleOffendingService(IPublicChannelDataSource source) : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => source.GetChannelsAsync([], stoppingToken);
    }
}
