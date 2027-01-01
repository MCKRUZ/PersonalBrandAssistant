using PBA.Domain.Entities;
using PBA.Domain.Enums;

namespace PBA.Application.Features.Content.Dtos;

public record PlatformPublishDto
{
    public Guid Id { get; init; }
    public Platform Platform { get; init; }
    public PublishStatus PublishStatus { get; init; }
    public string? PublishedUrl { get; init; }

    /// <summary>When it went out, or for a failure when it was last tried.</summary>
    public DateTimeOffset? PublishedAt { get; init; }

    public string? ErrorMessage { get; init; }
    public int RetryCount { get; init; }
    public DateTimeOffset? NextRetryAt { get; init; }

    /// <summary>An attempt is under way, so a failure shown here is the one before it.</summary>
    public bool IsPosting { get; init; }

    /// <summary>
    /// One row per platform. Every attempt at a slot adds a record, so a post that failed and later went
    /// out has both. Published wins, because a post that is out is out; otherwise the latest attempt.
    /// </summary>
    public static IReadOnlyList<PlatformPublishDto> CurrentPerPlatform(
        IEnumerable<ContentPlatformPublish> records,
        IReadOnlySet<(Guid ContentId, Platform Platform)> posting) =>
        records
            .GroupBy(p => p.Platform)
            .Select(attempts => attempts
                .OrderByDescending(p => p.Status == PublishStatus.Published)
                .ThenByDescending(p => p.PublishedAt)
                .First())
            .Select(p => new PlatformPublishDto
            {
                Id = p.Id,
                Platform = p.Platform,
                PublishStatus = p.Status,
                PublishedUrl = p.PublishedUrl,
                PublishedAt = p.PublishedAt,
                ErrorMessage = p.ErrorMessage,
                RetryCount = p.RetryCount,
                NextRetryAt = p.NextRetryAt,
                IsPosting = p.Status != PublishStatus.Published && posting.Contains((p.ContentId, p.Platform))
            })
            .ToList();
}
