namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// The one freeze per source (slice 7 plan 4.1, Q38): the split time, the settings and gates fixed at that moment,
/// and the scoring plan, so no one picks the scoring moment later. Never edited.
/// </summary>
public class FormatModelFreeze
{
    public Guid Id { get; init; } = Guid.NewGuid();
    // The split time T, and the retention clock.
    public DateTimeOffset FrozenAt { get; init; }
    public required string OutcomeSettingsJson { get; init; }
    // SHA-256 of OutcomeSettingsJson, hex.
    public required string OutcomeSettingsHash { get; init; }
    // One-sided tail of the ship range: 0.005 is a 99% range (Q40).
    public double RangeTail { get; init; }
    // Labeller versions whose hand check had passed at the freeze; every other label is treated as missing.
    public IReadOnlyList<string> AcceptedLabellerVersions { get; init; } = [];
    // The formats in this test and the slot count per format in force at the freeze.
    public IReadOnlyList<Guid> FormatIds { get; init; } = [];
    public int SlotsPerFormat { get; init; }
    // Test enrolment closes when every format's slots are full, or at this moment.
    public DateTimeOffset TestCloseBy { get; init; }
    public int GraceDays { get; init; }
    public int TrainingChannels { get; init; }
    // Start of the view-count epoch the training channels share; null before every boundary.
    public DateOnly? Epoch { get; init; }
    public DataSource Source { get; init; }
}
