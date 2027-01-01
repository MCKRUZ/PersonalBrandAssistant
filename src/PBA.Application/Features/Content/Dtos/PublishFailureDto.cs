using PBA.Domain.Enums;

namespace PBA.Application.Features.Content.Dtos;

/// <summary>One platform a post did not reach, waiting for a person to look at it.</summary>
public record PublishFailureDto
{
    public Guid ContentId { get; init; }
    public string Title { get; init; } = string.Empty;
    public ContentType ContentType { get; init; }
    public DateTimeOffset? ScheduledAt { get; init; }
    public PlatformPublishDto Publish { get; init; } = new();
}
