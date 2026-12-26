namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>The status report's rejection buckets: the enrolment labels, plus Unclassified for a data slip.</summary>
public enum RejectionBucket
{
    OverSubscriberCap,
    SubscribersHidden,
    AgeUndeterminable,
    StratumFull,
    TooOld,
    NeverReachedMinimumUploads,
    EvaluationError,
    Unclassified,
}
