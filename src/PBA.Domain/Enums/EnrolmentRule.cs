namespace PBA.Domain.Enums;

/// <summary>The five enrolment rules (value 5, MinimumUploads, was removed by owner decision Q23 and is never
/// reused). Every decision records a result for each one, so add no pseudo-rules here.</summary>
public enum EnrolmentRule
{
    Subscribers = 0,
    SubscribersVisible = 1,
    UploadHistoryAffordable = 2,
    StratumCapacity = 3,
    Age = 4
}
