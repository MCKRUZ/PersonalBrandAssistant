namespace PBA.Domain.Enums;

/// <summary>The six enrolment rules. Every decision records a result for each one, so add no pseudo-rules here.</summary>
public enum EnrolmentRule
{
    Subscribers = 0,
    SubscribersVisible = 1,
    UploadHistoryAffordable = 2,
    StratumCapacity = 3,
    Age = 4,
    MinimumUploads = 5
}
