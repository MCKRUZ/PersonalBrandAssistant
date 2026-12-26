namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// Own. One attempt at a quota day's collector pass. Written before any step runs and completed last, so a
/// row without <see cref="CompletedAt"/> is a pass that died. Each step's ending is a <see cref="CollectorStepRun"/>,
/// saved as the step ends. A day has at most three attempts; later ones run only the steps left to rerun.
/// </summary>
public class CollectorPassRun
{
    public Guid Id { get; init; } = Guid.NewGuid();

    // The America/Los_Angeles calendar day, matching Google's quota reset.
    public DateOnly QuotaDay { get; init; }

    public DataSource Source { get; init; }

    // 1, 2 or 3 within the quota day and source.
    public int Attempt { get; init; }

    // Retention clock.
    public DateTimeOffset StartedAt { get; init; }

    // Written last; a pass without it did not finish.
    public DateTimeOffset? CompletedAt { get; set; }

    // jsonb; the budgets and switches in force. Never a key.
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();
}
