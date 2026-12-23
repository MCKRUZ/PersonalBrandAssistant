namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>Everything the labeller may see about one video. There is deliberately no view, like, comment or
/// subscriber field: a label must not know how the video did, or the model would learn the outcome from its
/// own feature. A reflection test pins the property list.</summary>
public sealed record LabelInput(
    string VideoId, string Title, int? DurationSeconds, bool? LikelyShort, bool? MadeForKids, string? CategoryId);
