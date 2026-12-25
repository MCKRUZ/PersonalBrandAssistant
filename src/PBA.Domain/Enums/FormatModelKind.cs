namespace PBA.Domain.Enums;

/// <summary>
/// The models slice 7 freezes. B1 is slice 5's estimator refitted on the training channels; A0 is the penalised
/// logistic model on format alone; A adds what a channel posts early; B adds its early videos' day-7 flags.
/// Stored as int: never renumber.
/// </summary>
public enum FormatModelKind
{
    B1 = 0,
    A0 = 1,
    A = 2,
    B = 3
}
