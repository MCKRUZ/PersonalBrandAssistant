namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// One saved prediction for one test channel, made before its result is due and never edited (slice 7 plan 4.2).
/// PredictedAt comes from the database clock.
/// </summary>
public class FormatPrediction
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid VersionId { get; init; }
    public Guid CohortChannelId { get; init; }
    public Guid SnapshotId { get; init; }
    // Set by the database (now()); the retention clock.
    public DateTimeOffset PredictedAt { get; init; }
    public double Probability { get; init; }
    public DataSource Source { get; init; }
}
