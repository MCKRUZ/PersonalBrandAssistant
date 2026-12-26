using PBA.Domain.Enums;

namespace PBA.Infrastructure.Configuration;

/// <summary>Format Predictor settings, validated at startup by FormatPredictorOptionsValidator.
/// Gates are read through IOptionsMonitor on every pass, but in prod they come from compose environment
/// variables that don't reload, so a restart is the real switch.</summary>
public sealed class FormatPredictorOptions
{
    public const string SectionName = "FormatPredictor";

    /// <summary>Whether the collector runs at all. Retention runs regardless.</summary>
    public bool Enabled { get; init; }

    /// <summary>True when YouTube has accepted PBA's "Analytics & Reporting" use case for derived metrics
    /// and extended storage. The cross-owner question is asked in the application, but its answer is not a
    /// precondition (owner decision, 2026-12-22).</summary>
    public bool DerivedMetricsApproved { get; init; }

    /// <summary>Required when approved: the date plus the YouTube ticket or email reference.</summary>
    public string? ApprovalReference { get; init; }

    /// <summary>Lets retention apply the unapproved clocks after an earlier run saw approval (the downgrade guard).</summary>
    public bool ConfirmApprovalRevoked { get; init; }

    /// <summary>Fixture by default. YouTubeApi needs Publishing:YouTube:ApiKey, and calls only once approved.</summary>
    public FormatPredictorSource Source { get; init; } = FormatPredictorSource.Fixture;

    public FormatPredictorQuotaOptions Quota { get; init; } = new();
    public FormatPredictorRetentionOptions Retention { get; init; } = new();
    public FormatPredictorEnrolmentOptions Enrolment { get; init; } = new();
    public FormatPredictorDiscoveryOptions Discovery { get; init; } = new();
    public FormatPredictorTrackingOptions Tracking { get; init; } = new();
    public FormatPredictorLabellingOptions Labelling { get; init; } = new();
    public FormatPredictorResultsOptions Results { get; init; } = new();
    public FormatPredictorModelsOptions Models { get; init; } = new();
}
