namespace PBA.Domain.Enums;

/// <summary>A channel's state in the Format Predictor sample. Value 1 (Deferred) was removed by owner
/// decision Q23 and is never reused; the remaining values keep their stored numbers.</summary>
public enum CohortStatus
{
    Candidate = 0,
    Enrolled = 2,
    Rejected = 3,
    Vanished = 4
}
