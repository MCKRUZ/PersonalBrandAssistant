namespace PBA.Domain.Enums;

/// <summary>
/// How an owner prediction ended (slice 8 plan, Q48), from slice 5's outcome rule. Success, Failure and NeverStarted
/// (a failure with no video in the window) are scored; the others can't be, and show their reason and a worst case
/// that counts them as failures. A result still unsettled after the grace period is MissingReadings. Stored as int:
/// never renumber.
/// </summary>
public enum OwnerEnding
{
    Success = 0,
    Failure = 1,
    NeverStarted = 2,
    MissingReadings = 3,
    PoorlyWatched = 4,
    CrossedViewCountChange = 5
}
