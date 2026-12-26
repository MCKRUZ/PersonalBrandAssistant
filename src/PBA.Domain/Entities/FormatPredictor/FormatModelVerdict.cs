namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// A freeze's one scoring (slice 7 plan 5.3). FiguresJson holds every model's Brier score, the paired gains and
/// calibration with their ranges, the splits and the counts. Never edited.
/// </summary>
public class FormatModelVerdict
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid FreezeId { get; init; }
    public DateTimeOffset TestClosedAt { get; init; }
    public TestCloseReason CloseReason { get; init; }
    // Retention clock.
    public DateTimeOffset ScoredAt { get; init; }
    public ModelVerdictKind ModelA { get; init; }
    public ModelVerdictKind ModelB { get; init; }
    public int TestChannels { get; init; }
    public int ScoredChannels { get; init; }
    public required string FiguresJson { get; init; }
    public required string OutcomeSettingsHash { get; init; }
    public DataSource Source { get; init; }
}
