namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// Own (kept indefinitely). One row per source and labeller version, written on the version's first run. Holds
/// no YouTube data: the prompt hash and the format IDs the prompt listed (for drift checks and answer
/// validation), and the real-data hand-check gate once one is decided. A version with no Passed gate has not
/// passed.
/// </summary>
public class LabellerVersionRecord
{
    public DataSource Source { get; init; }
    public required string LabellerVersion { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public required string PromptHash { get; init; }

    // jsonb; the active formats the prompt listed, sorted by key.
    public IReadOnlyList<Guid> FormatIds { get; init; } = [];

    // Set only by a live-source sample closing as Passed or Failed.
    public LabelCheckGate? CheckGate { get; set; }
    public DateTimeOffset? CheckClosedAt { get; set; }
    public Guid? CheckSampleId { get; set; }
}
