namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// Derived (clock CreatedAt). One blind hand-check of a labeller version: at most one video per channel, drawn
/// with a stored seed. The result is computed once at close and never changes afterwards.
/// </summary>
public class LabelCheckSample
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; init; }
    public int Seed { get; init; }
    public required string LabellerVersion { get; init; }
    public int RequestedSize { get; init; }
    public int DrawnSize { get; init; }
    public int EligibleVideos { get; init; }
    public int EligibleChannels { get; init; }
    public DataSource Source { get; init; }

    public DateTimeOffset? ClosedAt { get; set; }

    // Frozen at close.
    public int? FormatAgreements { get; set; }
    public int? StoryAgreements { get; set; }
    public int? BothAgreements { get; set; }
    public int? Answered { get; set; }

    // Items that became unanswerable before an answer (title gone, title changed, video deleted).
    public int? Excluded { get; set; }
    public LabelCheckGate? Gate { get; set; }
}
