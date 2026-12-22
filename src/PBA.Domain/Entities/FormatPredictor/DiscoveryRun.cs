namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Derived. One date-ordered search.list call made during discovery.</summary>
public class DiscoveryRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid FormatDefinitionId { get; init; }
    public required string Query { get; init; }
    public DateTimeOffset PublishedAfter { get; init; }

    // Retention clock.
    public DateTimeOffset RanAt { get; init; }

    public int ResultCount { get; init; }
    public DataSource Source { get; init; }
}
