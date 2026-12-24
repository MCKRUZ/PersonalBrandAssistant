using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Wakes hourly and settles each quota day (Pacific) in at most three attempts. The pass record, not memory,
/// says what is left: the first attempt runs every step; a later one runs only the steps that never ended today
/// or whose ending reruns (slice 6's code table). It does nothing while the feature is disabled, and refuses to
/// collect while retention is unhealthy ("can't delete, don't collect"); a refusal is recorded but is neither an
/// attempt nor a settled day, so the next tick tries again. The data source is never injected here: it is
/// scoped, and is first built inside a pass, after the health check.
/// </summary>
public sealed class FormatPredictorCollectorService(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<FormatPredictorOptions> options,
    CollectorPassStore store,
    TimeProvider timeProvider,
    ILogger<FormatPredictorCollectorService> logger) : BackgroundService
{
    internal static readonly TimeSpan TickInterval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunPassAsync(stoppingToken);
            }
            // Only a real shutdown may end the loop: an HTTP timeout is also a cancellation error, and one that
            // escaped would stop the whole API, publishing included.
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Format Predictor collector pass failed; the next tick runs in {Interval}", TickInterval);
            }

            await Task.Delay(TickInterval, timeProvider, stoppingToken);
        }
    }

    internal async Task<CollectorPassOutcome> RunPassAsync(CancellationToken ct)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            return CollectorPassOutcome.Disabled;
        }

        var today = QuotaDay.For(timeProvider.GetUtcNow());
        var source = (DataSource)settings.Source;
        var day = await store.ReadDayAsync(today, source, ct);
        if (day.Settled)
        {
            return CollectorPassOutcome.AlreadyRanToday;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var verdict = await scope.ServiceProvider.GetRequiredService<IRetentionHealth>().CheckAsync(ct);
        if (!verdict.IsHealthy)
        {
            logger.LogWarning("Format Predictor collection refused ({Code}): {Reason}",
                PublicChannelErrorCodes.RetentionUnhealthy, verdict.Reason);
            await store.RecordRefusalAsync(today, source, verdict.Reason ?? PublicChannelErrorCodes.RetentionUnhealthy, ct);
            return CollectorPassOutcome.RetentionUnhealthy;
        }

        // Built only now, after the health check: steps take the data source.
        var steps = scope.ServiceProvider.GetServices<ICollectorStep>().Where(s => day.Needs(s.Name)).ToList();
        if (steps.Count == 0)
        {
            return CollectorPassOutcome.AlreadyRanToday;
        }

        var passId = await store.OpenAsync(today, source, day.Attempts + 1, CollectorSettingsSnapshot.Of(settings), ct);
        await RunStepsAsync(passId, steps, scope.ServiceProvider.GetRequiredService<CollectorStepContext>(), ct);
        await store.CompleteAsync(passId, ct);
        return CollectorPassOutcome.Ran;
    }

    private async Task RunStepsAsync(Guid passId, IReadOnlyList<ICollectorStep> steps, CollectorStepContext current,
        CancellationToken ct)
    {
        foreach (var step in steps)
        {
            current.Current = step.Name;
            StepOutcome outcome;
            try
            {
                outcome = await step.RunAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Format Predictor collector step {Step} failed; continuing with the next step", step.Name);
                outcome = StepOutcome.Threw;
            }

            await store.SaveStepAsync(passId, step.Name, outcome, ct);
            if (outcome.StopsPass)
            {
                logger.LogError("Format Predictor pass stopped after {Step}: {Ending}; check the API key", step.Name, outcome.Ending);
                return;
            }
        }
    }
}
