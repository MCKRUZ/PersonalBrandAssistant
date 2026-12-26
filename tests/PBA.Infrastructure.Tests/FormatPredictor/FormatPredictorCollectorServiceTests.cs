using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The collector is the only thing that spends quota on other channels' data. It must do nothing while
// disabled or while retention can't be trusted, run once per quota day, and survive a failing step.
public class FormatPredictorCollectorServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 19, 0, 0, TimeSpan.Zero); // noon Pacific

    private readonly InMemoryContextFactory _factory = new();
    private readonly TestClock _clock = new(Now);
    private readonly ScriptedPublicChannelDataSource _source = new();
    private readonly TestOptionsMonitor<FormatPredictorOptions> _options = new(new FormatPredictorOptions { Enabled = true });
    private readonly ListLogger<FormatPredictorCollectorService> _logger = new();
    private readonly List<string> _calls = [];
    private int _sourceResolves;

    private ServiceProvider Build(params Type[] steps)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => _factory.CreateDbContext());
        services.AddScoped<IRetentionHealth, RetentionHealth>();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton<Microsoft.Extensions.Options.IOptionsMonitor<FormatPredictorOptions>>(_options);
        services.AddScoped<IPublicChannelDataSource>(_ =>
        {
            Interlocked.Increment(ref _sourceResolves);
            return _source;
        });
        foreach (var step in steps)
        {
            services.AddScoped(typeof(ICollectorStep), step);
        }

        services.AddScoped<EnrolmentHistoryReader>();
        services.AddSingleton(_calls);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private FormatPredictorCollectorService Collector(ServiceProvider provider) =>
        new(provider.GetRequiredService<IServiceScopeFactory>(), _options, _clock, _logger);

    private void SeedRetentionRun(DateTimeOffset completedAt)
    {
        using var db = _factory.CreateDbContext();
        db.RetentionRuns.Add(new RetentionRun { StartedAt = completedAt, CompletedAt = completedAt });
        db.SaveChanges();
    }

    private Guid SeedFormat()
    {
        using var db = _factory.CreateDbContext();
        var format = new FormatDefinition
        {
            Key = "a", Name = "A", Description = "A", IsActive = true, CreatedAt = Now, SearchQueries = ["a query"],
        };
        db.FormatDefinitions.Add(format);
        db.SaveChanges();
        return format.Id;
    }

    [Fact]
    public async Task Collector_Disabled_MakesNoCalls()
    {
        SeedRetentionRun(Now);
        _options.CurrentValue = new FormatPredictorOptions { Enabled = false };
        await using var provider = Build(typeof(ChannelsLookupStep));
        var collector = Collector(provider);

        Assert.Equal(CollectorPassOutcome.Disabled, await collector.RunPassAsync(default));
        Assert.Equal((0, 0), (_sourceResolves, _source.ChannelsCalls));

        _options.CurrentValue = new FormatPredictorOptions { Enabled = true };
        Assert.Equal(CollectorPassOutcome.Ran, await collector.RunPassAsync(default));
    }

    [Fact]
    public async Task Collector_RetentionUnhealthy_MakesNoCalls()
    {
        await using var provider = Build(typeof(ChannelsLookupStep));
        var collector = Collector(provider);

        Assert.Equal(CollectorPassOutcome.RetentionUnhealthy, await collector.RunPassAsync(default));
        Assert.Equal((0, 0), (_sourceResolves, _source.ChannelsCalls));
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Warning
            && e.Message.Contains(PublicChannelErrorCodes.RetentionUnhealthy, StringComparison.Ordinal)
            && e.Message.Contains("no completed retention run", StringComparison.Ordinal));

        SeedRetentionRun(Now);
        Assert.Equal(CollectorPassOutcome.Ran, await collector.RunPassAsync(default));
    }

    [Fact]
    public async Task Collector_Enabled_RunsDiscoveryThenEnrolment()
    {
        SeedRetentionRun(Now);
        var stratum = SeedFormat();
        using (var db = _factory.CreateDbContext())
        {
            db.CohortChannels.Add(new CohortChannel
            {
                ChannelId = "FIXTURE_UCfound", StratumFormatId = stratum, FirstFoundAt = Now.AddDays(-1),
                Status = CohortStatus.Candidate, Source = DataSource.Fixture,
            });
            db.SaveChanges();
        }

        _source.OnSearch = _ =>
        {
            _calls.Add("search");
            return Task.FromResult(Result<SearchPage>.Success(new SearchPage([], null)));
        };
        _source.OnGetChannels = _ =>
        {
            _calls.Add("channels");
            return Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success([]));
        };
        await using var provider = Build(typeof(DiscoveryStep), typeof(EnrolmentEvaluator));

        Assert.Equal(CollectorPassOutcome.Ran, await Collector(provider).RunPassAsync(default));

        Assert.Equal(["search", "channels"], _calls);
        using var check = _factory.CreateDbContext();
        Assert.Single(check.EnrolmentDecisions);
    }

    [Fact]
    public async Task Collector_RunsOncePerQuotaDay()
    {
        SeedRetentionRun(Now);
        await using var provider = Build(typeof(ChannelsLookupStep));
        var collector = Collector(provider);

        Assert.Equal(CollectorPassOutcome.Ran, await collector.RunPassAsync(default));
        Assert.Equal(CollectorPassOutcome.AlreadyRanToday, await collector.RunPassAsync(default));
        Assert.Equal(1, _source.ChannelsCalls);

        _clock.Advance(TimeSpan.FromHours(13)); // 01:00 Pacific the next day; the retention run is 13 hours old
        Assert.Equal(CollectorPassOutcome.Ran, await collector.RunPassAsync(default));
        Assert.Equal(2, _source.ChannelsCalls);
    }

    [Fact]
    public async Task Collector_StepThrows_LaterStepsStillRun()
    {
        SeedRetentionRun(Now);
        await using var provider = Build(typeof(ThrowingStep), typeof(ChannelsLookupStep));

        Assert.Equal(CollectorPassOutcome.Ran, await Collector(provider).RunPassAsync(default));

        Assert.Equal(1, _source.ChannelsCalls);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException);
    }

    /// <summary>Stands in for enrolment: a second step that spends from the Shared bucket.</summary>
    private sealed class ChannelsLookupStep(IPublicChannelDataSource source) : ICollectorStep
    {
        public string Name => "ChannelsLookup";

        public Task RunAsync(CancellationToken ct) => source.GetChannelsAsync(["FIXTURE_UC1"], ct);
    }

    private sealed class ThrowingStep : ICollectorStep
    {
        public string Name => "Throwing";

        public Task RunAsync(CancellationToken ct) => throw new InvalidOperationException("step failed");
    }
}
