using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Whole collector passes through the production registrations (so a wrong DI order fails the tests), with only
/// the store, clock, options and data source replaced. The source is Metered(Recording(Fixture)) over the
/// container's own QuotaGuard and pacer, so recorded calls are only those the meter allowed.
/// </summary>
internal sealed class CollectorPassHarness : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly FormatPredictorCollectorService _collector;

    public CollectorPassHarness(SyntheticWorld world, IDbContextFactory<ApplicationDbContext>? factory = null,
        DateTimeOffset? start = null, FixtureSourceBehaviour? behaviour = null, IVideoLabeller? fixtureLabeller = null,
        ILoggerProvider? logs = null)
    {
        Factory = factory ?? new InMemoryContextFactory();
        Clock = new TestClock(start ?? EnrolmentTestHarness.Start);
        Recording = new RecordingPublicChannelDataSource(new FixturePublicChannelDataSource(world, Clock, behaviour));
        Configure();

        var services = new ServiceCollection();
        services.AddLogging(b =>
        {
            if (logs is not null)
            {
                b.AddProvider(logs);
            }
        });
        services.AddInfrastructureDependencies(FormatPredictorCompositionTests.Configuration(new()
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=pba_unit_test",
        }));
        services.RemoveAll<IDbContextFactory<ApplicationDbContext>>();
        services.AddSingleton(Factory);
        services.RemoveAll<ApplicationDbContext>();
        services.AddScoped(_ => Factory.CreateDbContext());
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(Clock);
        services.RemoveAll<IOptionsMonitor<FormatPredictorOptions>>();
        services.AddSingleton<IOptionsMonitor<FormatPredictorOptions>>(Options);
        // The production pacer waits with Task.Delay on the TimeProvider; TestClock has no timers, so a pass over
        // the per-minute limit would never return. The same pacer, with a wait that advances the test clock.
        services.RemoveAll<PerMinutePacer>();
        services.AddSingleton(new PerMinutePacer(Options, Clock, (wait, _) =>
        {
            Clock.Advance(wait);
            return Task.CompletedTask;
        }));
        if (fixtureLabeller is not null)
        {
            services.RemoveAllKeyed<IVideoLabeller>(LabellingStep.FixtureModel);
            services.AddKeyedSingleton(LabellingStep.FixtureModel, fixtureLabeller);
        }

        services.RemoveAll<IPublicChannelDataSource>();
        services.AddScoped<IPublicChannelDataSource>(sp => new MeteredPublicChannelDataSource(Recording,
            sp.GetRequiredService<IQuotaGuard>(), sp.GetRequiredService<PerMinutePacer>(),
            NullLogger<MeteredPublicChannelDataSource>.Instance, sp.GetRequiredService<CollectorStepContext>()));
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        _collector = new FormatPredictorCollectorService(_provider.GetRequiredService<IServiceScopeFactory>(), Options,
            new CollectorPassStore(Factory, Clock), Clock,
            NullLogger<FormatPredictorCollectorService>.Instance);
    }

    public IDbContextFactory<ApplicationDbContext> Factory { get; }
    public TestClock Clock { get; }
    public RecordingPublicChannelDataSource Recording { get; }
    public TestOptionsMonitor<FormatPredictorOptions> Options { get; } = new(new FormatPredictorOptions());

    /// <summary>Enabled and approved unless told otherwise; each part defaults to its production default.</summary>
    public void Configure(FormatPredictorTrackingOptions? tracking = null, FormatPredictorQuotaOptions? quota = null,
        FormatPredictorEnrolmentOptions? enrolment = null, bool approved = true, FormatPredictorLabellingOptions? labelling = null) =>
        Options.CurrentValue = new FormatPredictorOptions
        {
            Enabled = true, DerivedMetricsApproved = approved, ApprovalReference = approved ? "TEST-APPROVAL" : null,
            Tracking = tracking ?? new FormatPredictorTrackingOptions(),
            Quota = quota ?? new FormatPredictorQuotaOptions(),
            Enrolment = enrolment ?? new FormatPredictorEnrolmentOptions(),
            Labelling = labelling ?? new FormatPredictorLabellingOptions(),
        };

    /// <summary>Seeds a completed retention run now, so the collector's health check passes, then runs one pass.</summary>
    public async Task<CollectorPassOutcome> PassAsync()
    {
        await using (var db = Factory.CreateDbContext())
        {
            db.RetentionRuns.Add(new RetentionRun { StartedAt = Clock.GetUtcNow(), CompletedAt = Clock.GetUtcNow() });
            await db.SaveChangesAsync();
        }

        return await _collector.RunPassAsync(default);
    }

    /// <summary>For each day: advance 24 h, run the optional hook, then pass.</summary>
    public async Task PassDailyAsync(int days, Func<int, Task>? between = null)
    {
        for (var day = 0; day < days; day++)
        {
            Clock.Advance(TimeSpan.FromDays(1));
            if (between is not null)
            {
                await between(day);
            }

            await PassAsync();
        }
    }

    public void Seed(params object[] rows)
    {
        using var db = Factory.CreateDbContext();
        db.AddRange(rows);
        db.SaveChanges();
    }

    public List<T> All<T>() where T : class
    {
        using var db = Factory.CreateDbContext();
        return [.. db.Set<T>().AsNoTracking()];
    }

    /// <summary>The steps the production container resolves, in run order.</summary>
    public List<ICollectorStep> Steps()
    {
        using var scope = _provider.CreateScope();
        return [.. scope.ServiceProvider.GetServices<ICollectorStep>()];
    }

    public ValueTask DisposeAsync() => _provider.DisposeAsync();
}
