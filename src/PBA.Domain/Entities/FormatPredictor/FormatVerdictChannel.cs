namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// One channel a verdict scored, with the outcome it was scored with at the headline level. Deleted with its
/// channel; the verdict keeps its own figures. Never edited.
/// </summary>
public class FormatVerdictChannel
{
    public Guid VerdictId { get; init; }
    public Guid CohortChannelId { get; init; }
    public bool Succeeded { get; init; }
    // Retention clock: the verdict's scoring time.
    public DateTimeOffset ScoredAt { get; init; }
    public DataSource Source { get; init; }
}
