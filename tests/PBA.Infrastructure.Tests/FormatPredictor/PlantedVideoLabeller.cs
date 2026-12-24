using System.Security.Cryptography;
using System.Text;
using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Test-only (slice 5 plan 7.3): tags each video of a planted world with its channel's planted format, except a
/// fixed 10% of videos, picked by a hash of the video ID, which get the next format by key. So the labelled view's
/// agreement should come out near 90% for every format. <see cref="FixtureVideoLabeller"/> is left as it is.
/// </summary>
internal sealed class PlantedVideoLabeller(SyntheticWorld world) : IVideoLabeller
{
    public const int NoisePercent = 10;

    public Task<LabelAttempt> LabelAsync(LabelInput input, LabelContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var channel = world.FindVideo(input.VideoId)!.Value.Channel;
        var formats = context.Formats.OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
        var planted = formats.FindIndex(f => f.Key == PlantedWorld.FormatKey(channel.Queries[0]));
        var pick = IsNoisy(input.VideoId) ? (planted + 1) % formats.Count : planted;
        return Task.FromResult(LabelAttempt.Labelled(formats[pick].Id, StoryType.TrueStory));
    }

    public static bool IsNoisy(string videoId) =>
        BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(videoId)), 0) % 100 < NoisePercent;
}
