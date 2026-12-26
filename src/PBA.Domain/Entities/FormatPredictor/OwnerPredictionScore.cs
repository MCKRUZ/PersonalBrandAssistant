namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>How one owner prediction turned out (slice 8 plan, 4.3 and section 5). Written once, never edited.</summary>
public class OwnerPredictionScore
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid OwnerPredictionId { get; init; }
    // Set by the database (now()); the retention clock.
    public DateTimeOffset ScoredAt { get; init; }
    public OwnerEnding Ending { get; init; }
    // Whether the channel reached the level; null when the ending can't be scored.
    public bool? Reached { get; init; }
    // (probability - outcome)^2; null when the ending can't be scored.
    public double? Brier { get; init; }
    // The score with an unscorable ending counted as a failure; equal to Brier for a scored one.
    public double WorstCaseBrier { get; init; }
    // Whether the channel stopped posting (fewer than three uploads); shown beside the ending, never changes it.
    public bool StoppedPosting { get; init; }
    // The view-count change dates the rule used, read live at scoring (4.3), as JSON.
    public required string ViewCountEpochsJson { get; init; }
    public DataSource Source { get; init; }
}
