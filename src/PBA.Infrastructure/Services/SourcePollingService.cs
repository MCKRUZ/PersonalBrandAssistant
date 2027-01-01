using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.Ideas;
using PBA.Domain.Entities;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services;

/// <summary>Polls every enabled idea source, dispatching to the scraper registered (keyed DI) for the
/// source's type, then records each story and where it was seen. Generalizes the former RSS-only polling service.</summary>
public class SourcePollingService(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<SourcePollingOptions> options,
    ILogger<SourcePollingService> logger) : BackgroundService
{
    private const int LookbackHours = 48;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(options.CurrentValue.PollIntervalMinutes), stoppingToken);
            try
            {
                await PollAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Source polling cycle failed");
            }
        }
    }

    internal async Task PollAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var sources = await db.IdeaSources.Where(s => s.IsEnabled).ToListAsync(ct);
        if (sources.Count == 0) return;

        var attempted = 0;
        var failures = new List<(IdeaSource Source, Exception Error)>();

        foreach (var source in sources)
        {
            var scraper = scope.ServiceProvider.GetKeyedService<ISourceScraper>(source.Type);
            if (scraper is null)
            {
                logger.LogWarning("No scraper registered for source type {Type} ({Name})", source.Type, source.Name);
                continue;
            }

            attempted++;
            try
            {
                var since = source.LastSuccessAt ?? DateTimeOffset.UtcNow.AddHours(-LookbackHours);
                var items = await scraper.FetchAsync(source, since, ct);

                var stories = items
                    .Select(i => new ReportedStory(i.Title, Truncate(i.Description, 2000), i.Url, i.ThumbnailUrl,
                        source.Category, i.PublishedAt))
                    .ToList();
                var added = await StoryRecorder.RecordAsync(
                    db, StoryReporter.FromFeed(source), stories, DateTimeOffset.UtcNow, ct);

                source.LastPolledAt = DateTimeOffset.UtcNow;
                source.LastSuccessAt = DateTimeOffset.UtcNow;
                source.ConsecutiveFailures = 0;
                source.LastError = null;
                if (added.Count > 0)
                    logger.LogInformation("Source {Name}: {Count} new ideas", source.Name, added.Count);
            }
            catch (Exception ex)
            {
                source.LastError = ex.Message;
                source.LastPolledAt = DateTimeOffset.UtcNow;
                failures.Add((source, ex));
            }
        }

        CountFailures(failures, attempted);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Counts failures toward disabling a source, unless most sources were unreachable in the same
    /// cycle: that is an outage on our side, and a disabled source is never re-enabled automatically.</summary>
    private void CountFailures(IReadOnlyList<(IdeaSource Source, Exception Error)> failures, int attempted)
    {
        var unreachable = failures.Count(f => IsUnreachable(f.Error));
        var isOutage = unreachable * 2 > attempted;
        if (isOutage)
        {
            logger.LogError("{Unreachable} of {Attempted} sources unreachable; treating it as a local network outage",
                unreachable, attempted);
        }

        var maxFailures = options.CurrentValue.MaxConsecutiveFailures;
        foreach (var (source, error) in failures)
        {
            if (isOutage && IsUnreachable(error)) continue;

            source.ConsecutiveFailures++;
            if (source.ConsecutiveFailures >= maxFailures)
            {
                source.IsEnabled = false;
                logger.LogError(error, "Source {Name} disabled after {Count} consecutive failures",
                    source.Name, source.ConsecutiveFailures);
            }
            else
            {
                logger.LogWarning(error, "Source {Name} poll failed ({Count}/{Max})",
                    source.Name, source.ConsecutiveFailures, maxFailures);
            }
        }
    }

    // No status code means no HTTP response arrived (refused, DNS, TLS); a timeout surfaces as a cancellation.
    private static bool IsUnreachable(Exception ex) =>
        ex is HttpRequestException { StatusCode: null } or OperationCanceledException;

    private static string? Truncate(string? content, int maxLength) =>
        string.IsNullOrEmpty(content) || content.Length <= maxLength ? content : content[..maxLength];
}
