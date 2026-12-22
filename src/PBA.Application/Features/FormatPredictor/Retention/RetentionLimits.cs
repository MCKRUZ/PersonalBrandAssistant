namespace PBA.Application.Features.FormatPredictor.Retention;

/// <summary>
/// The configured retention limits, as plain values the Application layer can use. Mapped from
/// FormatPredictorRetentionOptions (Infrastructure) by the sweeper; startup validation has already
/// guaranteed every limit is within policy.
/// </summary>
public sealed record RetentionLimits(
    int SafetyMarginDays,
    int UnapprovedDays,
    int MetadataDays,
    int TextDays,
    int ConfirmationDays,
    int ApprovedMonths,
    int OwnTableDays);
