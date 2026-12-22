namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Metadata (30-day clock). Every column comes from one channels.list call; refreshed in place.</summary>
public class CohortChannelMetadata
{
    // Primary key and foreign key to CohortChannel (cascade). No separate Id.
    public Guid CohortChannelId { get; init; }

    public DateTimeOffset AccountCreatedAt { get; set; }
    public required string UploadsPlaylistId { get; set; }

    // Retention clock. Set only when every column in this row was re-read by the same call.
    public DateTimeOffset RefreshedAt { get; set; }

    public DataSource Source { get; set; }
}
