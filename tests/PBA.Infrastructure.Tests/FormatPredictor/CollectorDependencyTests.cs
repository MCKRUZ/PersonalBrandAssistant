using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Owner;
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
        [typeof(MeteredPublicChannelDataSource), typeof(ApprovalGatedPublicChannelDataSource),
            typeof(RetryTransientPublicChannelDataSource)];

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
        HashSet<Type> expected =
            [.. Wrappers, typeof(DiscoveryStep), typeof(TrackingStep), typeof(ExistenceSweepStep), typeof(EnrolmentEvaluator),
                // Slice 8: the owner's channels, tracked and swept by the study's own steps under their own names.
                typeof(OwnerTrackingStep), typeof(OwnerExistenceSweepStep),
                // Used only by EnrolmentEvaluator, inside the collector's scope.
                typeof(EnrolmentHistoryReader),
                // Slice 8 plan 4.1: registering an owner channel reads that one channel, in the owner's own request
                // and through the same gated, metered client. It is a request handler, never a hosted service.
                typeof(RegisterOwnerChannel.Handler)];
        Assert.Contains(typeof(DiscoveryStep), takers);
        Assert.Contains(typeof(TrackingStep), takers);
        Assert.Contains(typeof(ExistenceSweepStep), takers);
        Assert.DoesNotContain(typeof(ChannelVanishRule), takers);
        Assert.Contains(typeof(EnrolmentEvaluator), takers);
        Assert.DoesNotContain(typeof(LabellingStep), takers);
        Assert.DoesNotContain(typeof(ModellingStep), takers);
        Assert.Equal(expected, takers);
        // A helper may take the data source only if nothing but collector steps take the helper.
        Type[] helpers = [typeof(EnrolmentHistoryReader)];
        Assert.All(takers.Except(Wrappers).Except(helpers).Except([typeof(RegisterOwnerChannel.Handler)]), t => Assert.True(typeof(ICollectorStep).IsAssignableFrom(t), t.Name));
        Assert.All(helpers, h => Assert.All(
            ProductionAssemblies.SelectMany(a => a.GetTypes()).Where(t => t.GetConstructors()
                .Any(c => c.GetParameters().Any(p => p.ParameterType == h))),
            t => Assert.True(typeof(ICollectorStep).IsAssignableFrom(t), $"{t.Name} takes {h.Name}")));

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
        Assert.All(services.Where(d => d.ServiceType == typeof(ICollectorStep) || d.ServiceType == typeof(EnrolmentEvaluator)
                || d.ServiceType == typeof(VideoSettler) || d.ServiceType == typeof(ChannelVanishRule)
                || d.ServiceType == typeof(LabellingStep) || d.ServiceType == typeof(LlmVideoLabeller)
                || d.ServiceType == typeof(EnrolmentHistoryReader)
                || d.ServiceType == typeof(TrackingStep) || d.ServiceType == typeof(ExistenceSweepStep)),
            d => Assert.Equal(ServiceLifetime.Scoped, d.Lifetime));
        Assert.Single(services, d => d.ServiceType == typeof(VideoSettler));
        Assert.Single(services, d => d.ServiceType == typeof(ChannelVanishRule));

        // Registration order is run order: the owner's tracking, sweep and scoring, then discovery, tracking,
        // existence sweep, enrolment, labelling (those four resolved through their factories, because the owner
        // steps reuse the study's tracking and sweep), then modelling. Labelling and modelling take no YouTube data
        // source and spend no quota. CollectorStepOrderTests resolves the instances.
        var steps = services.Where(d => d.ServiceType == typeof(ICollectorStep)).ToList();
        Assert.Equal(9, steps.Count);
        Assert.Equal([typeof(OwnerTrackingStep), typeof(OwnerExistenceSweepStep), typeof(OwnerScoringStep), typeof(DiscoveryStep)],
            steps.Take(4).Select(d => d.ImplementationType));
        Assert.All(steps.Skip(4).Take(4), d => Assert.NotNull(d.ImplementationFactory));
        Assert.Equal(typeof(ModellingStep), steps[8].ImplementationType);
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
