using System.Collections.Concurrent;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Publishing;

/// <summary>
/// Lets one attempt at a time post a given piece of content to a given platform. Nothing in the database
/// says an attempt is running, and uploading a video takes minutes, so a retry and the scheduled post (or
/// two retries) could otherwise both send it.
///
/// Held in memory because one API process does all the publishing. A claim saved to the database would
/// leave a clip stuck if that process stopped halfway.
/// </summary>
internal static class PublishGate
{
    private static readonly ConcurrentDictionary<(Guid ContentId, Platform Platform), byte> InFlight = new();

    /// <summary>
    /// Claims every platform, or none. Null means one of them is being posted right now. Look up what has
    /// already been published after entering, not before.
    /// </summary>
    public static IDisposable? TryEnter(Guid contentId, params IEnumerable<Platform> platforms)
    {
        var claimed = new List<(Guid, Platform)>();
        foreach (var platform in platforms.Distinct())
        {
            if (!InFlight.TryAdd((contentId, platform), 0))
            {
                new Claim(claimed).Dispose();
                return null;
            }

            claimed.Add((contentId, platform));
        }

        return new Claim(claimed);
    }

    public static IReadOnlySet<(Guid ContentId, Platform Platform)> Posting() => InFlight.Keys.ToHashSet();

    private sealed class Claim(IReadOnlyList<(Guid, Platform)> posts) : IDisposable
    {
        public void Dispose()
        {
            foreach (var post in posts)
                InFlight.TryRemove(post, out _);
        }
    }
}
