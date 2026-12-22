namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Statistics. One per channel per quota day. Cascade-deleted with its channel.</summary>
public class CohortChannelSnapshot
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CohortChannelId { get; init; }
    public DateOnly CapturedOn { get; init; }

    // Null when hidden. The API rounds it to 3 significant figures.
    public long? Subscribers { get; init; }

    public long VideoCount { get; init; }

    // Retention clock.
    public DateTimeOffset CapturedAt { get; init; }

    public DataSource Source { get; init; }
}
