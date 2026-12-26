namespace PBA.Application.Features.FormatPredictor.Enrolment;

/// <summary>The rule thresholds the pure rules need. Mapped from FormatPredictorEnrolmentOptions by the
/// evaluator, because Application cannot reference Infrastructure (same pattern as RetentionLimits).</summary>
public sealed record EnrolmentThresholds(
    long SubscriberCapAtFirstSight, int MaxAgeDays, int MinimumUploads,
    int MaxUploadPages, int StratumTarget, int ReusedAccountGapDays);
