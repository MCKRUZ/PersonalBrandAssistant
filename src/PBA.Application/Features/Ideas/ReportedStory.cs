namespace PBA.Application.Features.Ideas;

/// <summary>A story as one reporter described it.</summary>
public sealed record ReportedStory(
    string Title,
    string? Description,
    string? Url,
    string? ThumbnailUrl,
    string? Category,
    DateTimeOffset PublishedAt)
{
    public IReadOnlyList<string> Tags { get; init; } = [];
}
