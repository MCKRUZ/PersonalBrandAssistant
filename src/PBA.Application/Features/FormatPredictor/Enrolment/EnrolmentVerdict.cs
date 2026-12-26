using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Enrolment;

/// <summary>Outcome is null exactly when NeedsUploadHistory is true: a provisional verdict that the
/// evaluator must never persist. Reasons always holds all five rules, in EnrolmentRules.EvaluationOrder.
/// UploadsSeen and UploadsPerWeek are set only on an Enrolled verdict: the posting figures at enrolment.</summary>
public sealed record EnrolmentVerdict(EnrolmentOutcome? Outcome, IReadOnlyList<EnrolmentReasonResult> Reasons,
    int? AgeDays, bool ReusedAccount, bool NeedsUploadHistory, long? UploadsSeen = null, double? UploadsPerWeek = null);
