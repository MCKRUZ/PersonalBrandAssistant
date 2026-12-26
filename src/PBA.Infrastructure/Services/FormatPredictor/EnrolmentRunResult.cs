namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>What one enrolment run decided. StopCode is null when the run finished its queue; otherwise it
/// is the PublicChannelErrorCodes value (a quota, rate or approval refusal) that ended the run early.</summary>
public sealed record EnrolmentRunResult(int Enrolled, int Rejected, int Deferred, int Vanished, int FailedAttempts, string? StopCode);
