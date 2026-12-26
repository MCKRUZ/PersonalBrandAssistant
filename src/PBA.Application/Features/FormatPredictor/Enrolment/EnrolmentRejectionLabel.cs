using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Enrolment;

/// <summary>
/// The one place stored reasons become a named rejection reason; the status endpoint counts by it. There
/// is deliberately no rejection-reason enum: the label is derived from the outcome and which rules failed.
/// </summary>
public static class EnrolmentRejectionLabel
{
    public const string SubscribersHidden = "SubscribersHidden";
    public const string OverSubscriberCap = "OverSubscriberCap";
    public const string AgeUndeterminable = "AgeUndeterminable";
    public const string StratumFull = "StratumFull";
    public const string TooOld = "TooOld";
    public const string NeverReachedMinimumUploads = "NeverReachedMinimumUploads";
    public const string EvaluationError = "EvaluationError";

    /// <summary>Null unless the outcome is Rejected, and null for a rejected shape the rules cannot produce.</summary>
    public static string? Of(EnrolmentOutcome outcome, IReadOnlyList<EnrolmentReasonResult> reasons)
    {
        if (outcome != EnrolmentOutcome.Rejected)
        {
            return null;
        }

        var failed = reasons.Where(r => r.Result == RuleResult.Failed).Select(r => r.Rule).ToHashSet();
        return failed switch
        {
            _ when failed.Contains(EnrolmentRule.SubscribersVisible) => SubscribersHidden,
            _ when failed.Contains(EnrolmentRule.Subscribers) => OverSubscriberCap,
            _ when failed.Contains(EnrolmentRule.UploadHistoryAffordable) => AgeUndeterminable,
            _ when failed.Contains(EnrolmentRule.StratumCapacity) => StratumFull,
            _ when failed.Contains(EnrolmentRule.Age) && failed.Contains(EnrolmentRule.MinimumUploads) => NeverReachedMinimumUploads,
            _ when failed.Contains(EnrolmentRule.Age) => TooOld,
            _ when failed.Count == 0 => EvaluationError,
            _ => null,
        };
    }
}
