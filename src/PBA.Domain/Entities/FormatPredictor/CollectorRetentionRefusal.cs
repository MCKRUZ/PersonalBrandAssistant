namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// Own. The collector's refusals on one quota day because retention was unhealthy. One row per day and source,
/// updated in place, so hourly retries leave one row. A refusal is neither an attempt nor a finished day.
/// </summary>
public class CollectorRetentionRefusal
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateOnly QuotaDay { get; init; }
    public DataSource Source { get; init; }
    public int Count { get; set; }
    public DateTimeOffset FirstAt { get; init; }

    // Retention clock.
    public DateTimeOffset LastAt { get; set; }

    public required string LastReason { get; set; }
}
