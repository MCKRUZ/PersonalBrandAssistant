namespace PBA.Domain.Entities.FormatPredictor;

using PBA.Domain.Enums;

/// <summary>
/// Derived (clock FirstAttemptAt). Our own tag for one video from one labeller version: a format (or none of
/// them) and a story type. Additive to YouTube's category, never a replacement. Holds no title and no model
/// text. Once LabelledAt is set the result never changes; a new labeller version writes new rows.
/// </summary>
public class VideoLabel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CohortVideoId { get; init; }
    public required string LabellerVersion { get; init; }

    // The model asked for. The client returns content only, so this is not the model that answered.
    public required string RequestedModel { get; init; }

    // SHA-256 of the rendered system prompt, hex.
    public required string PromptHash { get; init; }

    // Every call, saved before it is made.
    public int Calls { get; set; }

    // Bad answers only: not JSON, unknown format, unknown story type.
    public int Attempts { get; set; }

    // Calls that threw: transport, an empty reply, a refused request.
    public int CallFailures { get; set; }

    // Retention clock.
    public DateTimeOffset FirstAttemptAt { get; init; }
    public DateTimeOffset? LastAttemptAt { get; set; }

    // A short code, never model text or an exception message.
    public string? LastError { get; set; }

    // Set when Attempts or Calls reached its cap. An exhausted row stays unlabelled and counts as a failure.
    public DateTimeOffset? ExhaustedAt { get; set; }

    public DateTimeOffset? LabelledAt { get; set; }
    public Guid? FormatDefinitionId { get; set; }
    public bool IsNoneOfThese { get; set; }
    public StoryType? StoryType { get; set; }

    public DataSource Source { get; init; }
}
