namespace PBA.Domain.Enums;

/// <summary>A scored model's verdict (slice 7 plan 5.3). Stored as int: never renumber.</summary>
public enum ModelVerdictKind
{
    Ships = 0,
    DidNotBeat = 1,
    NotEnoughData = 2
}
