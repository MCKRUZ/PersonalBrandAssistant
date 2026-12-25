using PBA.Application.Common.Models;
using PBA.Domain.Common;

namespace PBA.Application.Common.Interfaces;

/// <summary>
/// Disconnects the owner's YouTube account, as YouTube API Services Developer Policies III.D.2 require of the
/// revoke option an API client offers: every YouTube token is revoked with Google first, then everything PBA
/// stored from that consent is deleted. If Google can't confirm a revocation, nothing is deleted, so the owner
/// can simply try again and no token is left live with its data gone.
/// This is the in-app half of III.D.2. The other half, deleting the data within 30 days when the owner revokes
/// on Google's own page or a token can no longer be refreshed, is YouTubeConsentCheck in PBA.Infrastructure.
/// </summary>
public interface IYouTubeDisconnector
{
    Task<Result<YouTubeDisconnectSummary>> DisconnectAsync(CancellationToken ct);
}
