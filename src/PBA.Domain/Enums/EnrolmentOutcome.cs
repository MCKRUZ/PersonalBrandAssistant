namespace PBA.Domain.Enums;

/// <summary>Outcome of one enrolment decision. Vanished is kept apart from Rejected so vanished channels never count as rejections.</summary>
public enum EnrolmentOutcome
{
    Enrolled = 0,
    Rejected = 1,
    Deferred = 2,
    Vanished = 3
}
