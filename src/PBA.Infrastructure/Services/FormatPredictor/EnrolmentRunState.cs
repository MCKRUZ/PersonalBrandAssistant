using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>Per-run state: one clock reading for every decision, the stratum counts, and the tallies.</summary>
internal sealed class EnrolmentRunState(DateTimeOffset now, FormatPredictorEnrolmentOptions settings, DataSource source)
{
    public DateTimeOffset Now { get; } = now;
    public FormatPredictorEnrolmentOptions Settings { get; } = settings;
    public DataSource Source { get; } = source;
    public EnrolmentThresholds Thresholds { get; } = new(settings.SubscriberCapAtFirstSight, settings.MaxAgeDays,
        settings.MinimumUploads, settings.MaxUploadPages, settings.StratumTarget, settings.ReusedAccountGapDays);
    public Dictionary<Guid, int> StratumCounts { get; set; } = [];
    public int FailedAttempts { get; set; }
    private readonly Dictionary<EnrolmentOutcome, int> _counts = [];

    // The stratum count grows only after an enrolment's save succeeds.
    public void Count(EnrolmentOutcome outcome, Guid stratumId)
    {
        _counts[outcome] = _counts.GetValueOrDefault(outcome) + 1;
        if (outcome == EnrolmentOutcome.Enrolled)
        {
            StratumCounts[stratumId] = StratumCounts.GetValueOrDefault(stratumId) + 1;
        }
    }

    public EnrolmentRunResult Result(string? stopCode) => new(
        _counts.GetValueOrDefault(EnrolmentOutcome.Enrolled), _counts.GetValueOrDefault(EnrolmentOutcome.Rejected),
        _counts.GetValueOrDefault(EnrolmentOutcome.Deferred), _counts.GetValueOrDefault(EnrolmentOutcome.Vanished),
        FailedAttempts, stopCode);
}
