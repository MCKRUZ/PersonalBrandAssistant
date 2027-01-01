using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Publishing;

/// <summary>
/// The right to run a content's slot. Nothing runs a slot again once its job has given up, so a job that
/// meets someone's early post or retry waits for it instead.
/// </summary>
internal static class ScheduledSlot
{
    private static readonly TimeSpan WaitBetweenTries = TimeSpan.FromSeconds(1);
    private static readonly ConcurrentDictionary<Guid, byte> Running = new();

    /// <summary>
    /// Claims every planned platform, waiting until they are free. Null means there is nothing to send, or
    /// another run of the same slot has it: after a restart the sweep and the job can both start one.
    /// </summary>
    public static async Task<IDisposable?> ClaimAsync(IAppDbContext db, Guid contentId, ILogger logger)
    {
        if (!Running.TryAdd(contentId, 0))
        {
            logger.LogWarning("The slot of content {ContentId} is already being run, skipping scheduled publish", contentId);
            return null;
        }

        IDisposable? platforms = null;
        try
        {
            platforms = await WaitForPlatformsAsync(db, contentId, logger);
        }
        finally
        {
            if (platforms is null)
                Running.TryRemove(contentId, out _);
        }

        return platforms is null ? null : new Claim(contentId, platforms);
    }

    private static async Task<IDisposable?> WaitForPlatformsAsync(IAppDbContext db, Guid contentId, ILogger logger)
    {
        for (var waited = false; ; waited = true)
        {
            // Read on each try: the content can be unscheduled or moved during the wait.
            var content = await db.Contents.AsNoTracking().FirstOrDefaultAsync(c => c.Id == contentId);
            if (content is not { Status: ContentStatus.Scheduled })
            {
                logger.LogWarning("Content {ContentId} is {Status}, skipping scheduled publish", contentId, content?.Status);
                return null;
            }

            if (waited && content.SlotIsAhead(DateTimeOffset.UtcNow))
            {
                logger.LogInformation("Content {ContentId} moved to a later slot, skipping this one", contentId);
                return null;
            }

            if (PublishGate.TryEnter(contentId, content.PlannedPlatforms()) is { } claim)
                return claim;

            if (!waited)
                logger.LogInformation("Content {ContentId} is already being posted. Its slot waits for that", contentId);
            await Task.Delay(WaitBetweenTries);
        }
    }

    private sealed class Claim(Guid contentId, IDisposable platforms) : IDisposable
    {
        public void Dispose()
        {
            platforms.Dispose();
            Running.TryRemove(contentId, out _);
        }
    }
}
