using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Enrolment;

/// <summary>Outcome is null exactly when NeedsUploadHistory is true: a provisional verdict that the
/// evaluator must never persist. Reasons always holds all six rules, in EnrolmentRules.EvaluationOrder.</summary>
public sealed record EnrolmentVerdict(EnrolmentOutcome? Outcome, IReadOnlyList<EnrolmentReasonResult> Reasons,
    int? AgeDays, bool ReusedAccount, bool NeedsUploadHistory);
