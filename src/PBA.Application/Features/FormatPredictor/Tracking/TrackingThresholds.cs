namespace PBA.Application.Features.FormatPredictor.Tracking;

/// <summary>
/// The tracking settings as plain values the Application rules use. Mapped from
/// FormatPredictorTrackingOptions.ToThresholds() (Infrastructure), because Application cannot reference
/// Infrastructure (same pattern as RetentionLimits and EnrolmentThresholds). Startup validation has already
/// guaranteed the ranges. ViewCountEpochs are dates meaning 00:00 UTC; lists are copies.
/// </summary>
public sealed record TrackingThresholds(
    int ObservationDays,
    int UploadsGraceDays,
    int EarlyReadingDay,
    int ReadingDay,
    int LateToleranceDays,
    int LikelyShortMaxSeconds,
    int VanishAfterMisses,
    int MinHoursBetweenMisses,
    int ExistenceRecheckDays,
    IReadOnlyList<DateOnly> ViewCountEpochs,
    IReadOnlyList<long> Levels)
{
    /// <summary>The publish time every result uses, from SettleBy alone, so a video whose metadata was deleted still
    /// settles on the right dates. Once a stats publish time exists, SettleBy was computed from it.</summary>
    public DateTimeOffset PublishBasis(DateTimeOffset settleBy) => PublishBasisOf(settleBy, ReadingDay, LateToleranceDays);

    public static DateTimeOffset PublishBasisOf(DateTimeOffset settleBy, int readingDay, int lateToleranceDays) =>
        settleBy - TimeSpan.FromDays(readingDay + lateToleranceDays);
}
