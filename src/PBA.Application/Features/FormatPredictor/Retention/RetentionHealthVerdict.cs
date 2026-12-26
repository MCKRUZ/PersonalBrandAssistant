using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Application.Features.FormatPredictor.Retention;

/// <summary>
/// "Can't delete, don't collect". <see cref="LastCompletedRun"/> lets the status report show failed tables,
/// counts and skipped deletes without a second query.
/// </summary>
public sealed record RetentionHealthVerdict(bool IsHealthy, string? Reason, RetentionRun? LastCompletedRun);
