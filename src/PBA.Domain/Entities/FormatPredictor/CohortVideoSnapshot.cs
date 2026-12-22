namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Statistics from videos.batchGetStats, one per video per quota day. Never updated.</summary>
public class CohortVideoSnapshot
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CohortVideoId { get; init; }

    // The Pacific quota day the reading was taken on (QuotaDay.For).
    public DateOnly CapturedOn { get; init; }

    public long Views { get; init; }

    // Null when hidden or disabled.
    public long? Likes { get; init; }
    public long? Comments { get; init; }

    // Retention clock.
    public DateTimeOffset CapturedAt { get; init; }

    public DataSource Source { get; init; }
}
