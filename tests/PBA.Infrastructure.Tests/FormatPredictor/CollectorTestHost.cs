using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>One in-memory database, clock, options and source shared by the collector's tests.</summary>
internal sealed class CollectorTestHost(DateTimeOffset now)
{
    private int _sourceResolves;

    public InMemoryContextFactory Factory { get; } = new();
    public TestClock Clock { get; } = new(now);
    public ScriptedPublicChannelDataSource Source { get; } = new();
    public TestOptionsMonitor<FormatPredictorOptions> Options { get; } = new(new FormatPredictorOptions { Enabled = true });
    public ListLogger<FormatPredictorCollectorService> Logger { get; } = new();
    public List<string> Calls { get; } = [];
    public int SourceResolves => _sourceResolves;

    /// <summary>Registers step types (built by DI) and step instances, in order: types first.</summary>
    public ServiceProvider Build(params object[] steps)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => Factory.CreateDbContext());
        services.AddScoped<IRetentionHealth, RetentionHealth>();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<Microsoft.Extensions.Options.IOptionsMonitor<FormatPredictorOptions>>(Options);
        services.AddScoped<IPublicChannelDataSource>(_ =>
        {
            Interlocked.Increment(ref _sourceResolves);
            return Source;
        });
        foreach (var step in steps)
        {
            if (step is Type type)
            {
                services.AddScoped(typeof(ICollectorStep), type);
            }
            else
            {
                services.AddScoped(_ => (ICollectorStep)step);
            }
        }

        services.AddScoped<EnrolmentHistoryReader>();
        services.AddScoped<CollectorStepContext>();
        services.AddSingleton(Calls);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public FormatPredictorCollectorService Collector(ServiceProvider provider) =>
        new(provider.GetRequiredService<IServiceScopeFactory>(), Options, new CollectorPassStore(Factory, Clock), Clock, Logger);

    public void SeedRetentionRun(DateTimeOffset completedAt) =>
        Seed(new RetentionRun { StartedAt = completedAt, CompletedAt = completedAt });

    public Guid SeedFormat()
    {
        var format = new FormatDefinition
        {
            Key = "a", Name = "A", Description = "A", IsActive = true, CreatedAt = Clock.GetUtcNow(), SearchQueries = ["a query"],
        };
        Seed(format);
        return format.Id;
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
}

/// <summary>A step that ends with the next scripted ending each time it runs, and counts its runs.</summary>
internal sealed class ScriptedStep(string name, params string[] endings) : ICollectorStep
{
    public string Name => name;
    public int Runs { get; private set; }

    public Task<StepOutcome> RunAsync(CancellationToken ct)
    {
        var ending = endings[Math.Min(Runs, endings.Length - 1)];
        Runs++;
        return Task.FromResult(new StepOutcome(ending, 1, ending == StepOutcome.Finished ? 1 : 0, 0));
    }
}
