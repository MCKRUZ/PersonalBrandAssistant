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

    public async Task<PublishRetryResult> RetryAsync(Guid publishRecordId, CancellationToken ct = default)
    {
        var record = await db.ContentPlatformPublishes
            .Include(p => p.Content)
            .FirstOrDefaultAsync(p => p.Id == publishRecordId, ct);

        if (record is null)
        {
            logger.LogWarning("Publish record {RecordId} not found for retry", publishRecordId);
            return new PublishRetryResult(RetryOutcome.Failed, "PBA no longer has a record of this post.");
        }

        if (record.Status == PublishStatus.Published)
        {
            logger.LogInformation("Publish record {RecordId} already published, skipping retry", publishRecordId);
            return new PublishRetryResult(RetryOutcome.AlreadyPublished, PublishedUrl: record.PublishedUrl);
        }

        if (record.Content is null)
        {
            logger.LogError("Content not found for publish record {RecordId}", publishRecordId);
            return new PublishRetryResult(RetryOutcome.Failed, "PBA no longer has the content of this post.");
        }

        PublishRetryResult outcome;
        using (var claim = PublishGate.TryEnter(record.ContentId, record.Platform))
        {
            if (claim is null)
            {
                logger.LogInformation("Content {ContentId} is already being posted to {Platform}, skipping retry of {RecordId}",
                    record.ContentId, record.Platform, publishRecordId);
                return new PublishRetryResult(RetryOutcome.AlreadyPosting);
            }

            outcome = await RetryOnceAsync(record, record.Content, ct);
        }

        // A held clip's content is still Scheduled. The publisher sees that its primary platform is out,
        // marks the content published, runs any other platforms and releases the held video. Without
        // this it would all wait for the sweep at the next restart. The publisher makes its own claim, so
        // this one has to be released first. Ahead of the slot it would send the other platforms early.
        if (record.Status == PublishStatus.Published
            && record.Platform == record.Content.PrimaryPlatform
            && record.Content is { ContentType: ContentType.SocialClip, Status: ContentStatus.Scheduled }
            && !record.Content.SlotIsAhead(DateTimeOffset.UtcNow))
            await publisher.PublishAsync(record.ContentId);

        return outcome;
    }

    private async Task<PublishRetryResult> RetryOnceAsync(
        ContentPlatformPublish record, Content content, CancellationToken ct)
    {
        // A post that failed at its slot and went out on a later sweep has a second, published record.
        // The failed one is still there to be retried, and retrying it would post twice.
        var published = await db.ContentPlatformPublishes.FirstOrDefaultAsync(p => p.ContentId == record.ContentId
            && p.Platform == record.Platform && p.Status == PublishStatus.Published, ct);
        if (published is not null)
        {
            logger.LogInformation("{Platform} already has content {ContentId}, skipping retry of {RecordId}",
                record.Platform, record.ContentId, record.Id);
            return new PublishRetryResult(RetryOutcome.AlreadyPublished, PublishedUrl: published.PublishedUrl);
        }

        if (!content.MayBePosted())
        {
            logger.LogWarning("Content {ContentId} is {Status}, not retrying it on {Platform}",
                content.Id, content.Status, record.Platform);
            return new PublishRetryResult(RetryOutcome.Failed,
                $"This post is in {content.Status}, so nothing was sent. Approve it before you post it.");
        }

        if (content.WillBeSentAgainAtItsSlot(record.Platform, DateTimeOffset.UtcNow))
        {
            record.ErrorMessage = $"Still scheduled for {content.ScheduledAt:u}. PBA will send it then, so nothing was sent now.";
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Content {ContentId} is scheduled for {ScheduledAt} on {Platform}, not retrying it early",
                content.Id, content.ScheduledAt, record.Platform);
            return new PublishRetryResult(RetryOutcome.StillScheduled, record.ErrorMessage, WaitingUntil: content.ScheduledAt);
        }

        var connector = serviceProvider.GetKeyedService<IPlatformConnector>(record.Platform);
        if (connector is null)
        {
            record.ErrorMessage = $"No connector registered for {record.Platform}";
            await db.SaveChangesAsync(ct);
            logger.LogError("No connector registered for platform {Platform}", record.Platform);
            return new PublishRetryResult(RetryOutcome.Failed, record.ErrorMessage);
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
        return record.Status == PublishStatus.Published
            ? new PublishRetryResult(RetryOutcome.Published, PublishedUrl: record.PublishedUrl)
            : new PublishRetryResult(RetryOutcome.Failed, record.ErrorMessage);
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
        // When it was last tried, as ContentPublisher records it: a clip is not repeated once it has failed at its slot.
        record.PublishedAt = DateTimeOffset.UtcNow;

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
