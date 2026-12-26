namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Derived key row. One per channel ever considered; parent of its metadata, snapshots and
/// enrolment decisions. Holds only IDs and PBA's own derived facts.</summary>
public class CohortChannel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string ChannelId { get; init; }

    // The format whose query found this channel first: its sampling stratum, not its analysed format.
    public Guid StratumFormatId { get; init; }

    public CohortStatus Status { get; set; }

    // Retention clock, and the first-come-first-served processing order.
    public DateTimeOffset FirstFoundAt { get; init; }

    public DateTimeOffset? EnrolledAt { get; set; }
    public int? AgeAtEnrolmentDays { get; set; }

    // A flag only, never a reason to reject.
    public bool ReusedAccount { get; set; }

    public int EvaluationCount { get; set; }
    public DateTimeOffset? NextEvaluationAt { get; set; }

    // Last time the API returned this channel. Approved statistics survive only while this is recent.
    public DateTimeOffset? LastConfirmedAt { get; set; }

    public DataSource Source { get; init; }
}
