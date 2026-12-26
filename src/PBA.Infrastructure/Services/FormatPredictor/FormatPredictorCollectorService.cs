using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Wakes hourly and runs at most one collection pass per quota day (Pacific). It does nothing while the
/// feature is disabled, and refuses to collect while retention is unhealthy ("can't delete, don't collect").
/// Neither refusal marks the day, so the next tick tries again. The data source is never injected here:
/// it is scoped, and is first built inside a pass, after the health check.
/// </summary>
public sealed class FormatPredictorCollectorService(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider,
    ILogger<FormatPredictorCollectorService> logger) : BackgroundService
{
    internal static readonly TimeSpan TickInterval = TimeSpan.FromHours(1);

    // In memory only: a restart can run a second pass on the same day, which the budget and quota guard bound.
    private DateOnly? _lastRunQuotaDay;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunPassAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Format Predictor collector pass failed; the next tick runs in {Interval}", TickInterval);
            }

            await Task.Delay(TickInterval, timeProvider, stoppingToken);
        }
    }

    internal async Task<CollectorPassOutcome> RunPassAsync(CancellationToken ct)
    {
        var settings = options.CurrentValue;
        var today = QuotaDay.For(timeProvider.GetUtcNow());
        if (!settings.Enabled)
        {
            return CollectorPassOutcome.Disabled;
        }

        if (_lastRunQuotaDay == today)
        {
            return CollectorPassOutcome.AlreadyRanToday;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var verdict = await scope.ServiceProvider.GetRequiredService<IRetentionHealth>().CheckAsync(ct);
        if (!verdict.IsHealthy)
        {
            logger.LogWarning("Format Predictor collection refused ({Code}): {Reason}",
                PublicChannelErrorCodes.RetentionUnhealthy, verdict.Reason);
            return CollectorPassOutcome.RetentionUnhealthy;
        }

        foreach (var step in scope.ServiceProvider.GetServices<ICollectorStep>())
        {
            try
            {
                await step.RunAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Format Predictor collector step {Step} failed; continuing with the next step", step.Name);
            }
        }

        _lastRunQuotaDay = today;
        return CollectorPassOutcome.Ran;
    }
}
