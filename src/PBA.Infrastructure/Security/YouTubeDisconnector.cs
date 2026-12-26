using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Common;
using PBA.Domain.Entities;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Security;

/// <summary>
/// Revokes every stored YouTube token with Google, then deletes the YouTube data PBA keeps
/// (the in-app revoke option of YouTube API Services Developer Policies III.D.2; YouTubeConsentCheck
/// covers consent revoked on Google's own page). If Google cannot confirm a revocation,
/// nothing is deleted, so the owner can retry without leaving a live token behind.
/// </summary>
public sealed class YouTubeDisconnector(
    IAppDbContext db,
    ITokenRevoker revoker,
    ILogger<YouTubeDisconnector> logger) : IYouTubeDisconnector
{
    public const string NotConfirmedMessage =
        "Google could not confirm the YouTube revocation, so nothing was deleted. Try again in a few minutes.";

    public const string DeleteFailedMessage =
        "Access was revoked with Google, but deleting PBA's copy of the YouTube data failed. Disconnect again to finish.";

    public async Task<Result<YouTubeDisconnectSummary>> DisconnectAsync(CancellationToken ct)
    {
        var credentials = await db.PlatformCredentials
            .Where(c => c.Platform == Platform.YouTube)
            .ToListAsync(ct);

        // From here on the request's token is ignored: once Google has revoked a token,
        // stopping halfway would leave PBA holding data with no consent behind it.
        var outcomes = new List<TokenRevokeOutcome>(credentials.Count);
        foreach (var credential in credentials)
            outcomes.Add(await revoker.RevokeAsync(credential, CancellationToken.None));

        if (outcomes.Contains(TokenRevokeOutcome.Failed))
        {
            logger.LogWarning("YouTube disconnect stopped: Google did not confirm {Count} of {Total} revocations",
                outcomes.Count(o => o == TokenRevokeOutcome.Failed), outcomes.Count);
            return Result<YouTubeDisconnectSummary>.Fail(NotConfirmedMessage);
        }

        try
        {
            var summary = await DeleteYouTubeDataAsync(credentials, outcomes.Contains(TokenRevokeOutcome.Unreadable));
            return Result<YouTubeDisconnectSummary>.Success(summary);
        }
        catch (DbUpdateException ex)
        {
            logger.LogError(ex, "YouTube tokens were revoked but the stored YouTube data could not be deleted");
            return Result<YouTubeDisconnectSummary>.Fail(DeleteFailedMessage);
        }
    }

    private async Task<YouTubeDisconnectSummary> DeleteYouTubeDataAsync(
        List<PlatformCredential> credentials, bool revokeAtGoogleNeeded)
    {
        var (snapshots, publishes) = await YouTubeDataEraser.EraseAsync(db, credentials, "YouTube was disconnected");

        logger.LogInformation(
            "YouTube disconnected: {Credentials} credentials and {Snapshots} snapshots deleted, {Publishes} publishes cleared, manual Google revoke needed: {Manual}",
            credentials.Count, snapshots, publishes, revokeAtGoogleNeeded);
        return new YouTubeDisconnectSummary(credentials.Count, snapshots, publishes, revokeAtGoogleNeeded);
    }
}
