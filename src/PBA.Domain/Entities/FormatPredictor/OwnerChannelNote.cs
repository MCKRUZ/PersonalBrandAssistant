namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// A dated note by the owner on one of his channels, such as a change of format (slice 8 plan, Q47). Never edited;
/// it goes only with its channel, so a note never disappears from beside a score it explains.
/// </summary>
public class OwnerChannelNote
{
    public const int MaxLength = 500;

    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CohortChannelId { get; init; }
    // Set by the database (now()).
    public DateTimeOffset WrittenAt { get; init; }
    public required string Text { get; init; }
    public DataSource Source { get; init; }
}
