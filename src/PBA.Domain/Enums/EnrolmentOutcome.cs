namespace PBA.Domain.Enums;

/// <summary>Outcome of one enrolment decision. Vanished is kept apart from Rejected so vanished channels never count as rejections.
/// Value 2 (Deferred) was removed by owner decision Q23 and is never reused.</summary>
public enum EnrolmentOutcome
{
    Enrolled = 0,
    Rejected = 1,
    Vanished = 3
}
