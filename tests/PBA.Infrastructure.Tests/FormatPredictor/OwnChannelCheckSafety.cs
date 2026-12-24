using System.Security.Cryptography;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>A stop that keeps the own-channel check to the owner's channel. Its message names no ID and no title.</summary>
internal sealed class OwnChannelSafetyException(string message) : Exception(message);

/// <summary>
/// The guards the own-channel live check (plan slice 6, section 4.3) runs before it calls or writes anything. Kept
/// apart from the check so the normal suite proves each one refuses what it must.
/// </summary>
internal static class OwnChannelCheckSafety
{
    /// <summary>The owner's channel (@matthewkruczek), already public in docker-compose.prod.yml. Pinned here, not read
    /// from the environment, so a wrong value can't point the check at a stranger's channel.</summary>
    public const string PinnedChannelId = "UCZ3-8txSHf0tsTbrm98p8_w";

    /// <summary>The owner's uploads playlist: a channel's is its ID with UC turned into UU.</summary>
    public const string PinnedUploadsPlaylistId = "UU" + "Z3-8txSHf0tsTbrm98p8_w";

    /// <summary>Has a character no YouTube ID can have, to see how Google answers an invalid ID.</summary>
    public const string MalformedVideoId = "FIXTURE!0001";

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    // An 11-character video ID carries 64 bits, so its last character holds only 4 of its 6; a 22-character channel
    // suffix's last character holds only 2. Any other last character would be malformed, not unused.
    public const string VideoIdLastCharacters = "AEIMQUYcgkosw048";
    private const string ChannelSuffixLastCharacters = "AQgw";

    /// <summary>Well-formed but random: the chance it names a real video is about one in ten billion.</summary>
    public static string RandomUnusedVideoId() => Random(10) + Pick(VideoIdLastCharacters);

    public static string RandomUnusedPlaylistId() => "UU" + Random(21) + Pick(ChannelSuffixLastCharacters);

    public static void EnsureOwnChannel(IEnumerable<string?> channelIds, string method)
    {
        if (channelIds.Any(id => !string.Equals(id, PinnedChannelId, StringComparison.Ordinal)))
        {
            throw new OwnChannelSafetyException(
                $"{method} answered with an item from another channel, or naming none; the check stopped and wrote nothing.");
        }
    }

    public static void EnsureOwnVideos(IEnumerable<string?> videoIds, IReadOnlySet<string> ownVideoIds, string method)
    {
        if (videoIds.Any(id => id is null || !ownVideoIds.Contains(id)))
        {
            throw new OwnChannelSafetyException(
                $"{method} answered with a video that isn't in the owner's uploads; the check stopped and wrote nothing.");
        }
    }

    /// <summary>
    /// The summary's path, refused anywhere inside a repository: a folder, or any of its parents, that holds
    /// <c>.git</c> (a folder, or a file in a worktree such as this one) or <c>PBA.slnx</c>.
    /// </summary>
    public static string SummaryPath(string directory, DateTimeOffset now)
    {
        var full = Path.GetFullPath(directory);
        for (var d = new DirectoryInfo(full); d is not null; d = d.Parent)
        {
            var git = Path.Combine(d.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git) || File.Exists(Path.Combine(d.FullName, "PBA.slnx")))
            {
                throw new OwnChannelSafetyException("The own-channel summary may not be written inside a repository.");
            }
        }

        return Path.Combine(full, $"pba-own-channel-check-{now:yyyyMMdd-HHmmss}.json");
    }

    private static string Random(int length) =>
        string.Create(length, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = Pick(Alphabet);
            }
        });

    private static char Pick(string characters) => characters[RandomNumberGenerator.GetInt32(characters.Length)];
}
