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

    // Written as Reserved, then updated to Succeeded, Failed, QuotaExceeded or RateLimited.
    public QuotaCallOutcome Outcome { get; set; }

    // The collector step that made the call; null outside a pass.
    public string? Step { get; init; }

    // Batch calls: distinct IDs asked for, and how many of those came back. A search has no Requested; its
    // Returned is the hits on the page. Null for other calls, and for a failed call.
    public int? Requested { get; set; }
    public int? Returned { get; set; }

    // Retention clock.
    public DateTimeOffset At { get; init; }
}
