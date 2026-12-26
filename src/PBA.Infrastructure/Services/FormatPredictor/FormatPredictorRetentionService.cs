using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Runs a retention pass at startup and then every hour, whether or not the Format Predictor is enabled:
/// switching the feature off must never stop expiry. It deliberately reads no Format Predictor options.
/// The first pass runs before any delay, so a host that was down for days catches up at once.
/// </summary>
public sealed class FormatPredictorRetentionService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<FormatPredictorRetentionService> logger) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunPassAsync(stoppingToken);
            await Task.Delay(Interval, timeProvider, stoppingToken);
        }
    }

    /// <summary>One pass in its own scope. A failure is logged and swallowed; the next pass runs an hour later.</summary>
    internal async Task RunPassAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var run = await scope.ServiceProvider.GetRequiredService<RetentionSweeper>().SweepAsync(ct);
            logger.LogInformation(
                "Format Predictor retention pass deleted {Deleted}; failed tables: {Failed}; approval-dependent deletes skipped: {Skipped}",
                run.DeletedByTable, run.FailedTables, run.ApprovalDependentDeletesSkipped);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Format Predictor retention pass failed; the next pass runs in {Interval}", Interval);
        }
    }
}
