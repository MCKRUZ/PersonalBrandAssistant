namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Derived. One enrolment decision for a channel, append-only. Cascade-deleted with its channel.</summary>
public class EnrolmentDecision
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CohortChannelId { get; init; }

    // Retention clock.
    public DateTimeOffset DecidedAt { get; init; }

    public EnrolmentOutcome Outcome { get; init; }

    // jsonb; one result per enrolment rule.
    public IReadOnlyList<EnrolmentReasonResult> Reasons { get; init; } = [];

    public required string RulesVersion { get; init; }
    public DataSource Source { get; init; }
}
