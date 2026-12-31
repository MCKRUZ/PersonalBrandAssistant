using PBA.Domain.Enums;

namespace PBA.Application.Common.Models;

public record PlatformPublishResult(
    bool Success,
    string? PublishedUrl,
    string? PlatformPostId,
    string? ErrorMessage
)
{
    public static PlatformPublishResult VideoNotSupported(Platform platform) =>
        new(false, null, null, $"Posting video to {platform} is not supported, so nothing was posted.");
}
