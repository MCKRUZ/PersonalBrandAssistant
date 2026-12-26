using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Application.Features.FormatPredictor.Queries;

public static class RejectionClassifier
{
    /// <summary>
    /// Bucket for a Rejected channel, from its latest decision. A missing or non-Rejected latest decision is
    /// Unclassified. Otherwise the label comes from EnrolmentRejectionLabel, the one place that names rejections,
    /// so the report can never disagree with enrolment (an age-out fails Age and MinimumUploads together).
    /// </summary>
    public static RejectionBucket Classify(EnrolmentDecision? latest)
    {
        var label = latest is null ? null : EnrolmentRejectionLabel.Of(latest.Outcome, latest.Reasons);
        return label switch
        {
            null => RejectionBucket.Unclassified,
            EnrolmentRejectionLabel.OverSubscriberCap => RejectionBucket.OverSubscriberCap,
            EnrolmentRejectionLabel.SubscribersHidden => RejectionBucket.SubscribersHidden,
            EnrolmentRejectionLabel.AgeUndeterminable => RejectionBucket.AgeUndeterminable,
            EnrolmentRejectionLabel.StratumFull => RejectionBucket.StratumFull,
            EnrolmentRejectionLabel.TooOld => RejectionBucket.TooOld,
            EnrolmentRejectionLabel.NeverReachedMinimumUploads => RejectionBucket.NeverReachedMinimumUploads,
            EnrolmentRejectionLabel.EvaluationError => RejectionBucket.EvaluationError,
            _ => throw new InvalidOperationException($"Unknown rejection label '{label}'."),
        };
    }
}
