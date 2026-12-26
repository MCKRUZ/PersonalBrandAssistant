namespace PBA.Domain.Enums;

/// <summary>Which model an owner prediction came from (slice 8 plan, Q45). Stored as int: never renumber.</summary>
public enum OwnerPredictionKind
{
    /// <summary>The overall rate across every format, kept so the owner's scores can be compared with it.</summary>
    B0 = 0,

    /// <summary>The live results page's per-format rate, pulled toward the overall rate when its sample is small.</summary>
    B1 = 1,

    /// <summary>Model A's "should I start this?" cell, only when Model A is in use.</summary>
    A = 2
}
