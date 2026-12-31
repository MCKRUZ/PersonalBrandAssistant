using System.Collections.Concurrent;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Entities;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Publishing;

public sealed class PublishRetryHandler(
    IAppDbContext db,
    IServiceProvider serviceProvider,
    IContentTransformer transformer,
    IBackgroundJobClient jobClient,
    IPlatformCapabilityReader capabilities,
    IContentPublisher publisher,
    ILogger<PublishRetryHandler> logger) : IPublishRetryHandler
{
    // [0] = initial retry (used by ContentPublisher), [1-2] = follow-up retries (used here)
    private static readonly TimeSpan[] BackoffDelays =
    [
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2)
    ];

    private const int MaxRetries = 3;

    // Posts being retried right now. A record stays Failed while its video uploads, so without this a
    // second click would post it again. In memory because one API process does all the publishing, and a
    // claim saved to the database would leave a clip stuck if that process stopped halfway.
    private static readonly ConcurrentDictionary<(Guid ContentId, Platform Platform), byte> InFlight = new();

    public async Task RetryAsync(Guid publishRecordId, CancellationToken ct = default)
    {
        var record = await db.ContentPlatformPublishes
            .Include(p => p.Content)
            .FirstOrDefaultAsync(p => p.Id == publishRecordId, ct);

        if (record is null)
        {
            logger.LogWarning("Publish record {RecordId} not found for retry", publishRecordId);
            return;
        }

        if (record.Status == PublishStatus.Published)
        {
            logger.LogInformation("Publish record {RecordId} already published, skipping retry", publishRecordId);
            return;
        }

        if (record.Content is null)
        {
            logger.LogError("Content not found for publish record {RecordId}", publishRecordId);
            return;
        }

        var post = (record.ContentId, record.Platform);
        if (!InFlight.TryAdd(post, 0))
        {
            logger.LogInformation("{Platform} retry of content {ContentId} is already running, skipping {RecordId}",
                record.Platform, record.ContentId, publishRecordId);
            return;
        }

        try
        {
            await RetryOnceAsync(record, record.Content, ct);
        }
        finally
        {
            InFlight.TryRemove(post, out _);
        }
    }

    private async Task RetryOnceAsync(ContentPlatformPublish record, Content content, CancellationToken ct)
    {
        // A post that failed at its slot and went out on a later sweep has a second, published record.
        // The failed one is still there to be retried, and retrying it would post twice.
        if (await db.ContentPlatformPublishes.AnyAsync(p => p.ContentId == record.ContentId
                && p.Platform == record.Platform && p.Status == PublishStatus.Published, ct))
        {
            logger.LogInformation("{Platform} already has content {ContentId}, skipping retry of {RecordId}",
                record.Platform, record.ContentId, record.Id);
            return;
        }

        if (WaitingForItsSlot(record, content))
        {
            record.ErrorMessage = $"Still scheduled for {content.ScheduledAt:u}. It will be posted then, so nothing was sent now.";
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Content {ContentId} is scheduled for {ScheduledAt} on {Platform}, not retrying it early",
                content.Id, content.ScheduledAt, record.Platform);
            return;
        }

        var connector = serviceProvider.GetKeyedService<IPlatformConnector>(record.Platform);
        if (connector is null)
        {
            record.ErrorMessage = $"No connector registered for {record.Platform}";
            await db.SaveChangesAsync(ct);
            logger.LogError("No connector registered for platform {Platform}", record.Platform);
            return;
        }

        try
        {
            var request = await BuildRequestAsync(record, content, ct);

            // From here the caller giving up must not matter. Uploading a clip outlasts the web proxy's
            // timeout, and a post that went out but was never recorded would be posted again.
            var result = await connector.PublishAsync(request, CancellationToken.None);

            if (result.Success)
            {
                record.Status = PublishStatus.Published;
                record.PublishedUrl = result.PublishedUrl;
                record.PlatformPostId = result.PlatformPostId;
                record.PublishedAt = DateTimeOffset.UtcNow;
                record.NextRetryAt = null;
                logger.LogInformation("Retry succeeded for {Platform} publish {RecordId}", record.Platform, record.Id);
            }
            else
            {
                HandleFailure(record, result.ErrorMessage ?? "Unknown error");
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Retry failed for {Platform} publish {RecordId}", record.Platform, record.Id);
            HandleFailure(record, ex.Message);
        }

        await db.SaveChangesAsync(CancellationToken.None);

        // A held clip's content is still Scheduled. The publisher sees that its primary platform is out,
        // marks the content published, runs any other platforms and releases the held video. Without
        // this it would all wait for the sweep at the next restart.
        if (record.Status == PublishStatus.Published
            && record.Platform == content.PrimaryPlatform
            && content is { ContentType: ContentType.SocialClip, Status: ContentStatus.Scheduled })
            await publisher.PublishAsync(record.ContentId);
    }

    private async Task<PlatformPublishRequest> BuildRequestAsync(
        ContentPlatformPublish record, Content content, CancellationToken ct)
    {
        var transformed = await transformer.TransformAsync(content, record.Platform, ct);

        var canonicalUrl = await db.ContentPlatformPublishes
            .Where(p => p.ContentId == record.ContentId
                     && p.Platform == content.PrimaryPlatform
                     && p.Status == PublishStatus.Published)
            .Select(p => p.PublishedUrl)
            .FirstOrDefaultAsync(ct);

        // Null once the content is out, and for a clip that was posted immediately and never held.
        // A connector that needs the video then fails instead of posting without it.
        var held = await db.HeldMedia.FindAsync([record.ContentId], ct);

        return new PlatformPublishRequest(
            content,
            transformed,
            content.Tags.AsReadOnly(),
            canonicalUrl,
            PublishMode.Publish,
            ReleaseTime(record, content),
            held is null
                ? null
                : new MediaAttachment(held.Data, held.FileName, held.ContentType, content.Title),
            CoverFrameOffsetMs: content.CoverFrameOffsetMs);
    }

    /// <summary>
    /// True for a post that failed, was rescheduled, and sits on a platform that cannot hold it: PBA posts
    /// it at the new slot, and sending it now would make it public early.
    /// </summary>
    private bool WaitingForItsSlot(ContentPlatformPublish record, Content content) =>
        content.Status == ContentStatus.Scheduled
        && content.ScheduledAt > DateTimeOffset.UtcNow
        && !capabilities.SupportsScheduling(record.Platform);

    /// <summary>
    /// The slot to send with a retry. A platform that takes a clip early and releases it itself must be
    /// told the slot, or the retry makes the clip public ahead of time. A slot already past means post now.
    /// </summary>
    private DateTimeOffset? ReleaseTime(ContentPlatformPublish record, Content content) =>
        content.ScheduledAt is { } slot
        && slot > DateTimeOffset.UtcNow
        && capabilities.SupportsScheduling(record.Platform)
            ? slot
            : null;

    private void HandleFailure(ContentPlatformPublish record, string errorMessage)
    {
        record.RetryCount++;
        record.Status = PublishStatus.Failed;
        record.ErrorMessage = errorMessage;

        // Never repeat a clip unattended: a failure can be an attempt that landed but answered late, and
        // a duplicate public video cannot be un-published. The retry button stays available.
        if (record.Content?.ContentType == ContentType.SocialClip)
        {
            record.NextRetryAt = null;
            logger.LogWarning("Retry of clip {RecordId} to {Platform} failed: {Error}. Not repeating it automatically",
                record.Id, record.Platform, errorMessage);
            return;
        }

        if (record.RetryCount < MaxRetries)
        {
            var delay = BackoffDelays[record.RetryCount];
            record.NextRetryAt = DateTimeOffset.UtcNow + delay;

            jobClient.Schedule<IPublishRetryHandler>(
                x => x.RetryAsync(record.Id, CancellationToken.None), delay);

            logger.LogWarning(
                "Retry {Attempt}/{Max} failed for {Platform} publish {RecordId}, next retry in {Delay}",
                record.RetryCount, MaxRetries, record.Platform, record.Id, delay);
        }
        else
        {
            record.NextRetryAt = null;
            logger.LogError(
                "Max retries ({Max}) reached for {Platform} publish {RecordId}. Manual intervention required",
                MaxRetries, record.Platform, record.Id);
        }
    }
}
