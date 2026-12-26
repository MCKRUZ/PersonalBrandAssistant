namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// One fitted model at one level, made at its freeze (slice 7 plan 4.1). ModelJson holds the fitted figures, the
/// imputation averages and, for A at the headline level, the owner table with its refit ranges. Fitted on collected
/// data, so it lives only in the database, never in the repository. Never edited.
/// </summary>
public class FormatModelVersion
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid FreezeId { get; init; }
    public FormatModelKind Kind { get; init; }
    public long Level { get; init; }
    public int TrainingChannels { get; init; }
    public int TrainingSuccesses { get; init; }
    public required string FeatureSetVersion { get; init; }
    public int Seed { get; init; }
    // The chosen L2 penalty; null for B1.
    public double? Penalty { get; init; }
    public required string ModelJson { get; init; }
    // Retention clock: the freeze time.
    public DateTimeOffset CreatedAt { get; init; }
    public DataSource Source { get; init; }
}
