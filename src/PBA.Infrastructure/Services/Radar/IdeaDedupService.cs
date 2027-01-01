using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.Radar;

/// <summary>Runs <see cref="StoryMerger"/> on a schedule.</summary>
public sealed class IdeaDedupService(
    IServiceScopeFactory scopeFactory,
    IOptions<ClusteringOptions> options,
    ILogger<IdeaDedupService> logger) : BackgroundService
{
    private readonly ClusteringOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DedupBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Idea dedup sweep failed");
            }

            await Task.Delay(TimeSpan.FromMinutes(_options.IntervalMinutes), stoppingToken);
        }
    }

    internal async Task DedupBatchAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<StoryMerger>().MergeBatchAsync(ct);
    }
}
