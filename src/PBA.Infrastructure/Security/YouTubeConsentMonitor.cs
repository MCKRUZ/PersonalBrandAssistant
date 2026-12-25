using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PBA.Infrastructure.Security;

// Runs YouTubeConsentCheck twice a day. Worst case, a revocation is deleted after about 28 days (up to 2.5 days
// to treat an unanswered token as dead, 25 days of grace, up to half a day to the next run), leaving about
// 2 days of the 30-day limit for time the host is down. A clear refusal from Google leaves about 4.5.
public sealed class YouTubeConsentMonitor(
    IServiceScopeFactory scopeFactory,
    ILogger<YouTubeConsentMonitor> logger) : BackgroundService
{
    private static readonly TimeSpan FirstRunDelay = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(FirstRunDelay, stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var check = scope.ServiceProvider.GetRequiredService<YouTubeConsentCheck>();
                await check.RunAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "YouTube consent check failed");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
