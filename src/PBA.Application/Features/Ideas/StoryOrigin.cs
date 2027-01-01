namespace PBA.Application.Features.Ideas;

/// <summary>The site a story's link leads to, which for a newsletter or aggregator is not the feed that carried it.</summary>
public static class StoryOrigin
{
    public static string? FromUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return null;

        var host = uri.Host.ToLowerInvariant();
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }
}
