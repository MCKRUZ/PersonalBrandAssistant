namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Own. One retention sweep, kept as evidence for the YouTube audit.</summary>
public class RetentionRun
{
    public Guid Id { get; init; } = Guid.NewGuid();

    // Retention clock.
    public DateTimeOffset StartedAt { get; init; }

    // Written last; a run without it did not finish.
    public DateTimeOffset? CompletedAt { get; set; }

    public bool ApprovedAtRun { get; init; }
    public bool ApprovalDependentDeletesSkipped { get; set; }

    // jsonb; rows deleted per table.
    public IReadOnlyDictionary<string, int> DeletedByTable { get; set; } = new Dictionary<string, int>();

    // jsonb; empty means a clean run.
    public IReadOnlyList<string> FailedTables { get; set; } = [];
}
