using PBA.Application.Features.FormatPredictor.Tracking;

namespace PBA.Infrastructure.Configuration;

/// <summary>
/// Daily tracking settings (slice 3). <see cref="ToThresholds"/> is the one mapping to the Application mirror,
/// <see cref="TrackingThresholds"/>; services read it once per run.
/// </summary>
public sealed class FormatPredictorTrackingOptions
{
    /// <summary>Videos published from a channel's enrolment up to this many days later are tracked.</summary>
    public int ObservationDays { get; init; } = 60;

    /// <summary>A channel's uploads are checked until ObservationDays plus this many days.</summary>
    public int UploadsGraceDays { get; init; } = 2;

    /// <summary>The early reading day (the day-7 row).</summary>
    public int EarlyReadingDay { get; init; } = 7;

    /// <summary>The reading day of the headline result (the day-14 row).</summary>
    public int ReadingDay { get; init; } = 14;

    /// <summary>A reading up to the reading day plus this many days still counts; late after the first day.</summary>
    public int LateToleranceDays { get; init; } = 2;

    /// <summary>A duration at or under this many seconds means "likely Short". A guess: the API gives no shape.</summary>
    public int LikelyShortMaxSeconds { get; init; } = 180;

    /// <summary>Counted misses before a video or an enrolled channel is marked Vanished.</summary>
    public int VanishAfterMisses { get; init; } = 2;

    /// <summary>A miss counts only on a later quota day and at least this many hours after the last counted miss.</summary>
    public int MinHoursBetweenMisses { get; init; } = 20;

    /// <summary>The existence sweep refreshes rows older than this; it must stay below every refreshed clock minus the margin.</summary>
    public int ExistenceRecheckDays { get; init; } = 25;

    /// <summary>Dates YouTube changed how views are counted, each meaning 00:00 UTC. Not initialised because the
    /// configuration binder adds configured items to an existing list; null means <see cref="DefaultViewCountEpochs"/>.</summary>
    public IReadOnlyList<DateOnly>? ViewCountEpochs { get; init; }

    /// <summary>View levels, exactly three, ascending. Not initialised for the same binder reason; null means
    /// <see cref="DefaultLevels"/>.</summary>
    public IReadOnlyList<long>? Levels { get; init; }

    public static IReadOnlyList<DateOnly> DefaultViewCountEpochs { get; } =
        [new DateOnly(2025, 3, 31), new DateOnly(2026, 8, 27), new DateOnly(2026, 11, 16)];

    public static IReadOnlyList<long> DefaultLevels { get; } = [1_000, 10_000, 100_000];

    public IReadOnlyList<DateOnly> ViewCountEpochsOrDefault() => ViewCountEpochs ?? DefaultViewCountEpochs;

    public IReadOnlyList<long> LevelsOrDefault() => Levels ?? DefaultLevels;

    public TrackingThresholds ToThresholds() => new(
        ObservationDays: ObservationDays,
        UploadsGraceDays: UploadsGraceDays,
        EarlyReadingDay: EarlyReadingDay,
        ReadingDay: ReadingDay,
        LateToleranceDays: LateToleranceDays,
        LikelyShortMaxSeconds: LikelyShortMaxSeconds,
        VanishAfterMisses: VanishAfterMisses,
        MinHoursBetweenMisses: MinHoursBetweenMisses,
        ExistenceRecheckDays: ExistenceRecheckDays,
        ViewCountEpochs: ViewCountEpochsOrDefault().ToArray(),
        Levels: LevelsOrDefault().ToArray());
}
