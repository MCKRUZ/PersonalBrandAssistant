namespace PBA.Domain.Enums;

/// <summary>A channel's state in the Format Predictor sample.</summary>
public enum CohortStatus
{
    Candidate = 0,
    Deferred = 1,
    Enrolled = 2,
    Rejected = 3,
    Vanished = 4
}
