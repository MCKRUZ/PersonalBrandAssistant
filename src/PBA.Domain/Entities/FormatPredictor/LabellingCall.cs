namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>Own (clock At). One LLM labelling call, saved before the call is made, so the daily cap survives a
/// restart. No foreign key: it is a spend record, not part of the video.</summary>
public class LabellingCall
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset At { get; init; }
    public DateOnly QuotaDay { get; init; }
    public Guid CohortVideoId { get; init; }
    public required string LabellerVersion { get; init; }
    public DataSource Source { get; init; }
}
