namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Derived key row for a tracked video (clock FirstSeenAt). Holds only IDs, times derived from the
/// publish time, and our own observations; YouTube's publish time lives in CohortVideoMetadata.</summary>
public class CohortVideo
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string VideoId { get; init; }
    public Guid CohortChannelId { get; init; }

    // Retention clock: when an uploads page first listed the video.
    public DateTimeOffset FirstSeenAt { get; init; }

    // Day-14 and day-7 deadlines (publish + reading day + tolerance), recomputed when the publish time changes.
    public DateTimeOffset SettleBy { get; set; }
    public DateTimeOffset EarlySettleBy { get; set; }

    public VideoTrackingStatus Status { get; set; }

    // Counted misses since last seen; LastMissAt is set only by a counted miss.
    public int ConsecutiveMisses { get; set; }
    public DateTimeOffset? LastMissAt { get; set; }

    // Last time the API returned it; keeps approved statistics alive.
    public DateTimeOffset? LastConfirmedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }

    // First omitted read since last seen. A confirm check is pending while this is set.
    public DateTimeOffset? AbsentSince { get; set; }
    public DateOnly? LastConfirmCheckOn { get; set; }
    public DateTimeOffset? VanishedAt { get; set; }

    // A vanished video listed again. It is not revived.
    public DateTimeOffset? ReappearedAt { get; set; }

    // The first stats publish time differed from the uploads-page time by more than an hour.
    public bool PublishTimeMismatch { get; set; }

    // Last time a details read brought a different title, or had to create the text row. A label is
    // title-changed when this is later than the label.
    public DateTimeOffset? TitleChangedAt { get; set; }

    // Null until duration is known. A guess: the API gives duration, not shape.
    public bool? LikelyShort { get; set; }

    public DataSource Source { get; init; }
}
