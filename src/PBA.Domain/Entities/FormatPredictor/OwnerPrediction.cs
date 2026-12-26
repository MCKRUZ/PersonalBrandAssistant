namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// One prediction for one of the owner's own channels, locked at registration before the channel's first upload and
/// never edited (slice 8 plan, Q42 and section 5). It stores what produced it, so the figure the owner was shown can
/// be recomputed and scored with exactly the settings in force.
/// </summary>
public class OwnerPrediction
{
    public Guid Id { get; init; } = Guid.NewGuid();
    // The owner's channel: a CohortChannel row under an owner source.
    public Guid CohortChannelId { get; init; }
    public OwnerPredictionKind Kind { get; init; }
    // Model A's frozen version, for Kind A only. Not a foreign key: retention may remove the freeze while this
    // record of what the owner was told must stay.
    public Guid? ModelVersionId { get; init; }
    public long Level { get; init; }
    // The registered format; null for B0, which is the overall rate.
    public Guid? FormatId { get; init; }
    public OwnerPlannedLength PlannedLength { get; init; }
    public double Probability { get; init; }
    // The 90% range shown with the figure.
    public double Low { get; init; }
    public double High { get; init; }
    // The sample behind the figure, as the results page counts it. For Model A, Channels is the format's training
    // channels and Successes and Failures are null: the frozen model stores no split of them.
    public int Channels { get; init; }
    public int? Successes { get; init; }
    public int? Failures { get; init; }
    // Start of the view-count epoch the figure was computed in, and the one the channel will be measured in.
    public DateOnly? Epoch { get; init; }
    public required string OutcomeSettingsJson { get; init; }
    // SHA-256 of OutcomeSettingsJson, hex.
    public required string OutcomeSettingsHash { get; init; }
    // For B1 and B0: every format's counts, the estimator's draws and seed and the data cut-off, as JSON.
    public required string InputsJson { get; init; }
    // Set by the database (now()); the retention clock.
    public DateTimeOffset PredictedAt { get; init; }
    public DataSource Source { get; init; }
}
