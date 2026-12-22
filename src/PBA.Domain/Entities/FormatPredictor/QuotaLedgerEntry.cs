namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Own. One metered API call, written by the quota guard in its own context before the call.</summary>
public class QuotaLedgerEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();

    // The America/Los_Angeles calendar day, matching Google's quota reset.
    public DateOnly QuotaDay { get; init; }

    public QuotaBucket Bucket { get; init; }
    public required string Method { get; init; }
    public int Units { get; init; }
    public DataSource Source { get; init; }

    // Written as Reserved, then updated to Succeeded, Failed or QuotaExceeded.
    public QuotaCallOutcome Outcome { get; set; }

    // Retention clock.
    public DateTimeOffset At { get; init; }
}
