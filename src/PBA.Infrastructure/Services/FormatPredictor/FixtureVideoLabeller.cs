using System.Security.Cryptography;
using System.Text;
using PBA.Domain.Enums;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The fixture source's labeller. Calls nothing and spends nothing: fixture titles carry no format signal, so an
/// LLM would only spend tokens on noise. From a SHA-256 of the video ID it picks a format (or none) and a story
/// type, rejects every call for a fixed 3% of IDs (they exhaust) and fails the first two calls for another 2%
/// (they recover on the third), so the failure and recovery paths run on fixtures.
/// </summary>
public sealed class FixtureVideoLabeller : IVideoLabeller
{
    public const int RejectedPercent = 3;
    public const int FailingPercent = 2;
    public const int FailingCalls = 2;

    public Task<LabelAttempt> LabelAsync(LabelInput input, LabelContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input.VideoId));
        var bucket = BitConverter.ToUInt32(hash, 0) % 100;
        if (bucket < RejectedPercent)
        {
            return Task.FromResult(LabelAttempt.Rejected(LabelAttempt.NotJson));
        }

        if (bucket < RejectedPercent + FailingPercent && context.CallNumber <= FailingCalls)
        {
            return Task.FromResult(LabelAttempt.CallFailed(LabelAttempt.Timeout));
        }

        var formats = context.Formats.OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
        var pick = (int)(BitConverter.ToUInt32(hash, 4) % (uint)(formats.Count + 1));
        var storyTypes = Enum.GetValues<StoryType>();
        var story = storyTypes[BitConverter.ToUInt32(hash, 8) % (uint)storyTypes.Length];
        return Task.FromResult(LabelAttempt.Labelled(pick < formats.Count ? formats[pick].Id : null, story));
    }
}
