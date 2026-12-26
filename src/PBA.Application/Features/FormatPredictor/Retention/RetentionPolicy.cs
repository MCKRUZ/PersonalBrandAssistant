using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Retention;

/// <summary>Turns a retention class, the approval state and the limits into a delete-before instant.</summary>
public static class RetentionPolicy
{
    /// <summary>
    /// Delete-before instant for a class: the limit minus SafetyMarginDays. Rows whose clock is strictly
    /// earlier are deleted. Approval lengthens only Derived and Statistics.
    /// </summary>
    public static DateTimeOffset CutoffFor(RetentionClass retentionClass, bool approved, RetentionLimits limits, DateTimeOffset now) =>
        retentionClass switch
        {
            RetentionClass.Derived or RetentionClass.Statistics => approved
                ? now.AddMonths(-limits.ApprovedMonths).AddDays(limits.SafetyMarginDays)
                : DaysBack(limits.UnapprovedDays, limits, now),
            RetentionClass.Metadata => DaysBack(limits.MetadataDays, limits, now),
            RetentionClass.Text => DaysBack(limits.TextDays, limits, now),
            RetentionClass.Own => DaysBack(limits.OwnTableDays, limits, now),
            _ => throw new ArgumentOutOfRangeException(nameof(retentionClass), retentionClass, "Unknown retention class."),
        };

    /// <summary>Null when the rule is kept indefinitely; otherwise the class cutoff.</summary>
    public static DateTimeOffset? CutoffFor(RetentionRule rule, bool approved, RetentionLimits limits, DateTimeOffset now) =>
        rule.KeptIndefinitely ? null : CutoffFor(rule.Class, approved, limits, now);

    /// <summary>Approved statistics survive only while the parent's LastConfirmedAt is at or after this.</summary>
    public static DateTimeOffset ConfirmationCutoff(RetentionLimits limits, DateTimeOffset now) =>
        DaysBack(limits.ConfirmationDays, limits, now);

    private static DateTimeOffset DaysBack(int limitDays, RetentionLimits limits, DateTimeOffset now) =>
        now.AddDays(-(limitDays - limits.SafetyMarginDays));
}
