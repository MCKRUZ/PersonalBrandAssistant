namespace PBA.Infrastructure.Configuration;

/// <summary>Enrolment rule thresholds (slice 2). None of them can lengthen data retention.</summary>
public sealed class FormatPredictorEnrolmentOptions
{
    /// <summary>Stamped on every enrolment decision. Bump it when a rule or threshold changes.</summary>
    public string RulesVersion { get; init; } = "2026-12-22";

    /// <summary>Rejected at or above this, on the first evaluation only (owner decision Q8).</summary>
    public long SubscriberCapAtFirstSight { get; init; } = 25000;

    /// <summary>Rejected as too old once this many days have passed since the first public upload (owner decision Q2).</summary>
    public int MaxAgeDays { get; init; } = 120;

    /// <summary>Fewer public uploads than this means Deferred.</summary>
    public int MinimumUploads { get; init; } = 3;

    public int DeferredRecheckDays { get; init; } = 7;

    /// <summary>A channel whose video count exceeds MaxUploadPages x 50 is rejected as age-undeterminable
    /// without paging. Ten pages caps paging at 10 shared units per channel.</summary>
    public int MaxUploadPages { get; init; } = 10;

    /// <summary>Channels enrolled per format stratum.</summary>
    public int StratumTarget { get; init; } = 50;

    /// <summary>Flagged (never rejected) when the account predates the first upload by more than this.</summary>
    public int ReusedAccountGapDays { get; init; } = 365;

    public int MaxEvaluationAttempts { get; init; } = 5;
}
