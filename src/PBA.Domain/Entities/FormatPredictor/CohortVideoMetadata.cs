namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Metadata (30-day clock). Every column comes from one videos.batchGetStats result; refreshed in place.</summary>
public class CohortVideoMetadata
{
    // Primary key and foreign key to CohortVideo (cascade). No separate Id.
    public Guid CohortVideoId { get; init; }

    public DateTimeOffset PublishedAt { get; set; }
    public int DurationSeconds { get; set; }

    // Retention clock. Set only when every column in this row was re-read by the same call.
    public DateTimeOffset RefreshedAt { get; set; }

    public DataSource Source { get; set; }
}
