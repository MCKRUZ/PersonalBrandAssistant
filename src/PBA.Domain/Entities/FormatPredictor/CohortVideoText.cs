namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Text (the 30-day clock always applies) from videos.list; refreshed in place.</summary>
public class CohortVideoText
{
    // Primary key and foreign key to CohortVideo (cascade). No separate Id.
    public Guid CohortVideoId { get; init; }

    public required string Title { get; set; }

    // Retention clock. Set only when the title was re-read.
    public DateTimeOffset RefreshedAt { get; set; }

    public DataSource Source { get; set; }
}
