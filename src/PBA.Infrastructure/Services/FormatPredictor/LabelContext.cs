using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>A run's fixed labelling inputs, plus which call this is for the video (1-based, counted before it is made).</summary>
public sealed record LabelContext(IReadOnlyList<LabelFormat> Formats, string SystemPrompt, string Model, int CallNumber);
