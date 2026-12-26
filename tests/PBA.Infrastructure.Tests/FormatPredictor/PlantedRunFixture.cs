using System.Diagnostics;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Runs one planted world through the whole collector on its own Postgres container, once per test class, and
/// keeps what the checks need: the world, the page, how long each took and the channels as stored.
/// </summary>
public abstract class PlantedRunFixture : IAsyncLifetime
{
    private readonly ChannelAnalyticsDbFixture _database = new();

    internal abstract int Seed { get; }

    internal abstract IReadOnlyList<double> Rates { get; }

    internal SyntheticWorld World { get; private set; } = null!;

    internal FormatPredictorResultsDto Page { get; private set; } = null!;

    internal TimeSpan RunTime { get; private set; }

    internal TimeSpan PageTime { get; private set; }

    internal IReadOnlyList<CohortChannel> Channels { get; private set; } = [];

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        World = PlantedWorld.Generate(Seed, Rates);
        var watch = Stopwatch.StartNew();
        await using var h = await PlantedWorld.RunAsync(World, new PostgresContextFactory(_database.Options));
        RunTime = watch.Elapsed;
        Channels = h.All<CohortChannel>();

        // The page is computed on request: time a second request, after the first has warmed the query cache.
        await PlantedWorld.ResultsAsync(h);
        watch.Restart();
        Page = await PlantedWorld.ResultsAsync(h);
        PageTime = watch.Elapsed;
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    /// <summary>The planted truth of each enrolled channel, by format key.</summary>
    internal ILookup<string, PlantedChannel> EnrolledTruth()
    {
        var enrolled = Channels.Where(c => c.EnrolledAt is not null).Select(c => c.ChannelId).ToHashSet(StringComparer.Ordinal);
        return World.Planted.Where(p => enrolled.Contains(p.ChannelId)).ToLookup(p => PlantedWorld.FormatKey(p.Query));
    }

    /// <summary>Visible subscribers under the cap, by format key: the channels that compete for a slot.</summary>
    internal IReadOnlyDictionary<string, int> EligibleByFormat() => World.Channels
        .Where(PlantedWorld.Eligible)
        .GroupBy(c => PlantedWorld.FormatKey(c.Queries[0]))
        .ToDictionary(g => g.Key, g => g.Count());

    internal int StatusCount(CohortStatus status) => Channels.Count(c => c.Status == status);
}

public sealed class PlantedWinnerRun : PlantedRunFixture
{
    // Planted 0 is far ahead of the rest, so naming it needs no luck in the draws.
    internal override int Seed => 5501;

    internal override IReadOnlyList<double> Rates => [0.60, 0.15, 0.12, 0.10, 0.08, 0.05];
}

public sealed class PlantedEqualRun : PlantedRunFixture
{
    internal override int Seed => 5502;

    internal override IReadOnlyList<double> Rates => [0.12, 0.12, 0.12, 0.12, 0.12, 0.12];
}
