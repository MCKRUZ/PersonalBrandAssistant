namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Metadata (30-day clock) from videos.list; refreshed in place.</summary>
public class CohortVideoFlags
{
    // Primary key and foreign key to CohortVideo (cascade). No separate Id.
    public Guid CohortVideoId { get; init; }

    public bool MadeForKids { get; set; }
    public required string CategoryId { get; set; }

    // Retention clock. Set only when every column in this row was re-read by the same call.
    public DateTimeOffset RefreshedAt { get; set; }

    public DataSource Source { get; set; }
}
