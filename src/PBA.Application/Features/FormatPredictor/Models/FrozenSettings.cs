using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Application.Features.FormatPredictor.Tracking;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>The cut-offs a feature record is built with (slice 7 plan 3.1, 3.2).</summary>
public sealed record SnapshotRules(
    int AsOfDaysA, int AsOfDaysB, int EarlyDays, int EarlyVideos, int LabelWaitDays, int EarlyReadingDay, int ReadingDay,
    int LateToleranceDays)
{
    public DateTimeOffset PublishBasis(DateTimeOffset settleBy) =>
        TrackingThresholds.PublishBasisOf(settleBy, ReadingDay, LateToleranceDays);

    public static SnapshotRules From(ModelsSettingsView m, TrackingThresholds t) => new(
        m.AsOfDaysA, m.AsOfDaysB, m.EarlyDays, m.EarlyVideos, m.LabelWaitDays, t.EarlyReadingDay, t.ReadingDay, t.LateToleranceDays);
}

/// <summary>
/// Every setting the test depends on, stored in the freeze row (plan 5.3: every input to scoring is fixed at the
/// freeze). After a freeze, feature records, predictions and scoring read these, never the live settings, except the
/// view-count change dates, which FreezeStore takes live (plan 5.4).
/// </summary>
public sealed record FrozenSettings(
    OutcomeSettings Outcome, IReadOnlyList<long> Levels, ModelsSettingsView Models, SnapshotRules Snapshots,
    string FeatureSetVersion)
{
    public long HeadlineLevel => Outcome.Level;

    public OutcomeSettings At(long level) => Outcome with { Level = level };

    public static FrozenSettings From(FormatPredictorSettingsView s) => new(
        CohortJudge.SettingsFor(s, s.Tracking.Levels[1], onTimeOnly: false), s.Tracking.Levels, s.Models,
        SnapshotRules.From(s.Models, s.Tracking), FeatureSet.Version);
}
