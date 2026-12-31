namespace PBA.Application.Common.Models;

using PBA.Domain.Entities;
using PBA.Domain.Enums;

/// <param name="HostedMediaUrl">
/// A public URL for media that has ALREADY been staged, for connectors whose transport fetches
/// media by URL (Buffer, Meta). Set when PBA held the post until its slot and therefore staged the
/// clip up front — by then the original bytes are long gone, so <paramref name="Media"/> is null and
/// this is the only handle on the video. A connector that gets this must use it rather than staging
/// again; staging twice would leave an orphaned object and pay to store the same clip twice.
/// A connector whose platform takes uploaded bytes (YouTube, LinkedIn) downloads it first; ignoring it
/// publishes the post without its video.
/// </param>
/// <param name="CoverFrameOffsetMs">
/// Which frame becomes the post's cover, in milliseconds from the start. Null means the connector
/// picks. A supplied value must win: these are chosen per clip by whoever cut it, and a connector
/// guessing by duration lands somewhere else entirely.
/// </param>
public record PlatformPublishRequest(
    Content Content,
    string TransformedContent,
    IReadOnlyList<string> Tags,
    string? CanonicalUrl,
    PublishMode Mode,
    DateTimeOffset? ScheduledAt,
    MediaAttachment? Media = null,
    string? HostedMediaUrl = null,
    int? CoverFrameOffsetMs = null
)
{
    /// <summary>
    /// Whether this post is a video, however it arrived. A clip whose video is missing still counts, so
    /// a text-only platform refuses it instead of publishing the caption alone.
    /// </summary>
    public bool IsVideoPost =>
        Media is { IsVideo: true }
        || HostedMediaUrl is not null
        || Content.ContentType == ContentType.SocialClip;
}
