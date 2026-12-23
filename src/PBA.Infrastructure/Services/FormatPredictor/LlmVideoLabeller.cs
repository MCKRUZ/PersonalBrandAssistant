using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The live sources' labeller: one call through the app's central AI layer at temperature 0, then the strict
/// parser. It logs nothing, and a failed call becomes a fixed code: the exception is neither logged nor kept,
/// because a provider's error text can quote the title.
/// </summary>
public sealed class LlmVideoLabeller(ISidecarClient client) : IVideoLabeller
{
    public async Task<LabelAttempt> LabelAsync(LabelInput input, LabelContext context, CancellationToken ct)
    {
        string reply;
        try
        {
            reply = await client.SendPromptAsync(context.SystemPrompt, VideoLabelPrompt.RenderUser(input), context.Model,
                temperature: 0, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return LabelAttempt.CallFailed(LabelAttempt.CodeFor(ex));
        }

        return VideoLabelParser.Parse(reply, context.Formats);
    }
}
