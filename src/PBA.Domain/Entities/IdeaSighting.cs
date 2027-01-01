namespace PBA.Domain.Entities;

/// <summary>One place a story turned up. There is one row per (idea, reporter): a feed that lists the same
/// story on every poll is still a single sighting.</summary>
public class IdeaSighting
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid IdeaId { get; set; }

    /// <summary>The feed that carried the story; null when an outside sender reported it.</summary>
    public Guid? IdeaSourceId { get; set; }

    /// <summary>Identifies the reporter even after its feed is renamed or deleted.</summary>
    public required string ReporterKey { get; set; }
    public required string ReporterName { get; set; }

    /// <summary>The link as this reporter gave it.</summary>
    public string? Url { get; set; }
    public DateTimeOffset PublishedAt { get; set; }

    /// <summary>When PBA first saw the story at this reporter.</summary>
    public DateTimeOffset SeenAt { get; set; }

    public Idea? Idea { get; set; }
    public IdeaSource? IdeaSource { get; set; }
}
