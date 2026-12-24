namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// What one model may know about one enrolled channel at its as-of time (slice 7 plan 3.1). Written once and never
/// edited, so a feature can't change after the moment it describes. FeaturesJson holds our own derived values only:
/// channel facts fixed at enrolment and, per counted early video, its internal row ID, Shorts flag, story-type label
/// with its labeller version and day-7 flags, with missing values left missing. Never a title, a YouTube metadata
/// field or a view count.
/// </summary>
public class ModelFeatureSnapshot
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CohortChannelId { get; init; }
    // A or B.
    public FormatModelKind Model { get; init; }
    public DateTimeOffset AsOfAt { get; init; }
    // Retention clock.
    public DateTimeOffset WrittenAt { get; init; }
    // Written after the day it was due, after an outage. It reads by the same cut-offs, so it comes out the same.
    public bool IsLate { get; init; }
    public required string FeaturesJson { get; init; }
    public DataSource Source { get; init; }
}
