namespace PBA.Infrastructure.Configuration;

/// <summary>Retention limits. Every limit is applied minus SafetyMarginDays, so a 30-day rule deletes at 29.</summary>
public sealed class FormatPredictorRetentionOptions
{
    public int SafetyMarginDays { get; init; } = 1;

    /// <summary>Derived and statistics rows while unapproved.</summary>
    public int UnapprovedDays { get; init; } = 30;

    /// <summary>Metadata refresh clock. Approval never lengthens it.</summary>
    public int MetadataDays { get; init; } = 30;

    /// <summary>Text rows (video titles). Always 30; approval never lengthens it.</summary>
    public int TextDays { get; init; } = 30;

    /// <summary>Approved statistics survive only while their parent (the channel for channel snapshots, the video for
    /// video snapshots) was confirmed within this window.</summary>
    public int ConfirmationDays { get; init; } = 30;

    /// <summary>Derived and statistics rows once approved.</summary>
    public int ApprovedMonths { get; init; } = 36;

    /// <summary>Quota ledger and retention run log. Format definitions are always kept.</summary>
    public int OwnTableDays { get; init; } = 400;
}
