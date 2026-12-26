using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>Tags one video with a format (or none of them) and a story type. Never throws for a failed call:
/// a failure comes back as <see cref="LabelAttemptKind.CallFailed"/>. Cancellation still throws.</summary>
public interface IVideoLabeller
{
    Task<LabelAttempt> LabelAsync(LabelInput input, LabelContext context, CancellationToken ct);
}
