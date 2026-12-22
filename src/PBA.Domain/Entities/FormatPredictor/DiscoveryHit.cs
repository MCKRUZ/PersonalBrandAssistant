namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Derived. One result of a discovery run, in rank order. Cascade-deleted with its run.</summary>
public class DiscoveryHit
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid DiscoveryRunId { get; init; }
    public int Rank { get; init; }
    public required string VideoId { get; init; }
    public required string ChannelId { get; init; }

    // Retention clock.
    public DateTimeOffset FoundAt { get; init; }

    public DataSource Source { get; init; }
}
