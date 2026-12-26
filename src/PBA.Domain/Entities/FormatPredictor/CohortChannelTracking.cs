namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Derived coverage record: how well one enrolled channel was watched. One per channel.</summary>
public class CohortChannelTracking
{
    // Primary key and foreign key to CohortChannel (cascade). No separate Id.
    public Guid CohortChannelId { get; init; }

    // Retention clock.
    public DateTimeOffset StartedAt { get; init; }

    public DataSource Source { get; init; }

    public int UploadsChecksSucceeded { get; set; }

    // Only errors, rate limits and quota stops count; not-found is not a coverage failure.
    public int UploadsChecksFailed { get; set; }

    public DateTimeOffset? LastSuccessfulCheckAt { get; set; }

    // Quota day of the last uploads check, succeeded or failed, so a second pass that day neither re-checks
    // nor double-counts.
    public DateOnly? LastUploadsCheckOn { get; set; }

    public DateTimeOffset? WindowClosedAt { get; set; }

    public int ConsecutiveMisses { get; set; }
    public DateTimeOffset? LastMissAt { get; set; }

    // Set when an uploads check comes back not-found: the stored "channel check pending" marker.
    public DateTimeOffset? AbsentSince { get; set; }

    // Quota day of the last channels.list check made by ChannelVanishRule.
    public DateOnly? LastChannelCheckOn { get; set; }
}
