namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Derived day-7 or day-14 result, written once and never changed. Our judgement, never YouTube's
/// number. Flags and age are null exactly when Status is Missing.</summary>
public class CohortVideoOutcome
{
    // Together the primary key: one row per video per reading day.
    public Guid CohortVideoId { get; init; }
    public int Day { get; init; }

    // Retention clock.
    public DateTimeOffset SettledAt { get; init; }

    // Publish + Day days. Kept because a vanished video's publish time is deleted with its metadata.
    public DateTimeOffset DueAt { get; init; }

    public ReadingStatus Status { get; init; }

    // Real age of the chosen reading, in hours.
    public double? AgeHours { get; init; }

    // The levels in force when the row was written, so a later config change can't alter what flags mean.
    public long Level1 { get; init; }
    public long Level2 { get; init; }
    public long Level3 { get; init; }
    public bool? ReachedLevel1 { get; init; }
    public bool? ReachedLevel2 { get; init; }
    public bool? ReachedLevel3 { get; init; }

    // Start date of the view-count epoch the video was published in; null before every boundary.
    public DateOnly? EpochStartedOn { get; init; }
    public bool CrossedEpochChange { get; init; }

    // The likely-Short guess at settle time; null means unknown.
    public bool? LikelyShort { get; init; }

    public DataSource Source { get; init; }
}
