namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Own (kept). One content format the predictor studies. Seeded from format-definitions.json;
/// the owner may edit it and the seed never overwrites edits.</summary>
public class FormatDefinition
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Key { get; init; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public FormatLength ExpectedLength { get; set; }

    // jsonb; 1 to 3 search queries.
    public IReadOnlyList<string> SearchQueries { get; set; } = [];

    // 1..5. Shown beside the odds, never blended into them.
    public int AiFeasibility { get; set; }
    public int WorkPerVideo { get; set; }

    public RatingStatus RatingStatus { get; set; }
    public bool IsActive { get; set; }

    // Retention clock. Set by the caller from TimeProvider; no wall-clock default.
    public DateTimeOffset CreatedAt { get; init; }
}
