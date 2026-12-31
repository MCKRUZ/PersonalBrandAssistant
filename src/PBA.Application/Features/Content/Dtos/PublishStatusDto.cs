namespace PBA.Application.Features.Content.Dtos;

public record PublishStatusDto
{
    public Guid ContentId { get; init; }

    /// <summary>At least one platform is being posted to. It may have no row in <see cref="Platforms"/> yet.</summary>
    public bool IsPosting { get; init; }

    public IReadOnlyList<PlatformPublishDto> Platforms { get; init; } = [];
}
