namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>What one enrolment run decided. StopCode is null when the run finished its queue; otherwise it
/// is the PublicChannelErrorCodes value (a quota, rate or approval refusal) that ended the run early.</summary>
public sealed record EnrolmentRunResult(int Enrolled, int Rejected, int Vanished, int FailedAttempts, string? StopCode)
{
    /// <summary>Candidates awaiting evaluation when the run started.</summary>
    public int Awaiting { get; init; }

    public StepOutcome ToOutcome() =>
        StepOutcome.FromStops(StopCode, null, Awaiting, Enrolled + Rejected + Vanished + FailedAttempts);
}
