namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// Derived (clock CreatedAt), cascade-deleted with its sample. The LLM's answer is copied here when the sample is
/// drawn, so what is compared can't move later. The owner's answer is never shown beside the LLM's until close.
/// </summary>
public class LabelCheckItem
{
    public Guid SampleId { get; init; }
    public int Position { get; init; }

    // Set null when the video row is deleted; the item then can't be answered.
    public Guid? CohortVideoId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    public Guid? LlmFormatDefinitionId { get; init; }
    public bool LlmIsNoneOfThese { get; init; }
    public StoryType? LlmStoryType { get; init; }

    // The label was exhausted: counted as a disagreement on both fields.
    public bool LlmFailed { get; init; }

    public Guid? OwnerFormatDefinitionId { get; set; }
    public bool OwnerIsNoneOfThese { get; set; }
    public StoryType? OwnerStoryType { get; set; }
    public DateTimeOffset? AnsweredAt { get; set; }

    public DateTimeOffset? DroppedAt { get; set; }
    public LabelCheckDropReason? DropReason { get; set; }

    public DataSource Source { get; init; }
}
