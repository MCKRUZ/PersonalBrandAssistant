namespace PBA.Application.Common.Models;

/// <summary>What a YouTube disconnect removed: stored credentials, channel and video statistics rows, and
/// publish records whose YouTube video ID, link and counts were cleared. RevokeAtGoogleNeeded is true when a
/// stored token could not be read, so PBA could not revoke it and the owner must remove access on Google's page.</summary>
public sealed record YouTubeDisconnectSummary(
    int CredentialsDeleted, int SnapshotsDeleted, int PublishesCleared, bool RevokeAtGoogleNeeded);
