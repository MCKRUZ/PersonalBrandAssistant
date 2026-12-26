namespace PBA.Domain.Enums;

/// <summary>A quota ledger row's outcome. Every outcome counts toward the ceiling.</summary>
public enum QuotaCallOutcome
{
    Reserved = 0,
    Succeeded = 1,
    Failed = 2,
    QuotaExceeded = 3
}
