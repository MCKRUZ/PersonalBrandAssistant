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
/// (the in-app revoke option of YouTube API Services Developer Policies III.D.2; see IYouTubeDisconnector
/// for the half that is not built). If Google cannot confirm a revocation,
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

    private const string DisconnectedBeforePublish = "YouTube was disconnected before this was published.";
    private const string DisconnectedAfterFailure = "YouTube was disconnected. The earlier error was deleted with the YouTube data.";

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
        var snapshots = await db.ChannelMetricSnapshots
            .Where(s => s.Platform == Platform.YouTube)
            .ToListAsync(CancellationToken.None);
        var publishes = await db.ContentPlatformPublishes
            .Where(p => p.Platform == Platform.YouTube)
            .ToListAsync(CancellationToken.None);

        db.PlatformCredentials.RemoveRange(credentials);
        db.ChannelMetricSnapshots.RemoveRange(snapshots);
        foreach (var publish in publishes)
            ClearYouTubeData(publish);

        await db.SaveChangesAsync(CancellationToken.None);

        logger.LogInformation(
            "YouTube disconnected: {Credentials} credentials and {Snapshots} snapshots deleted, {Publishes} publishes cleared, manual Google revoke needed: {Manual}",
            credentials.Count, snapshots.Count, publishes.Count, revokeAtGoogleNeeded);
        return new YouTubeDisconnectSummary(credentials.Count, snapshots.Count, publishes.Count, revokeAtGoogleNeeded);
    }

    // Keeps PBA's own record that something was published and when; removes what came from YouTube,
    // including error text, which can hold the channel's title, id and handle or Google's own messages.
    private static void ClearYouTubeData(ContentPlatformPublish publish)
    {
        publish.PlatformPostId = null;
        publish.PublishedUrl = null;
        publish.Likes = 0;
        publish.Comments = 0;
        publish.Shares = 0;
        publish.Views = 0;
        publish.MetricsRefreshedAt = null;
        publish.NextRetryAt = null;

        if (publish.Status == PublishStatus.Pending)
        {
            publish.Status = PublishStatus.Failed;
            publish.ErrorMessage = DisconnectedBeforePublish;
        }
        else
        {
            publish.ErrorMessage = publish.Status == PublishStatus.Failed ? DisconnectedAfterFailure : null;
        }
    }
}
