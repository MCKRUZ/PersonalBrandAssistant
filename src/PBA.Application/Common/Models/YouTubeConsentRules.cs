namespace PBA.Application.Common.Models;

/// <summary>
/// YouTube API Services Developer Policies III.D.2: when the owner revokes PBA's access on Google's own page,
/// or a token can no longer be refreshed, PBA must delete the YouTube data stored under that consent within
/// 30 calendar days of the revocation. PBA deletes it 25 days after it first finds the tokens dead, which
/// leaves room for the revocation having happened before PBA noticed and for the host being down a few days.
/// </summary>
public static class YouTubeConsentRules
{
    public const int DeleteAfterDays = 25;

    /// <summary>How long Google may answer a refresh with neither yes nor no (an outage, or a deleted or
    /// misconfigured OAuth client) before PBA treats the token as dead. PBA cannot see a revocation while
    /// that lasts, so it counts against the 30 days: with 25 days of grace and a check every 12 hours the worst
    /// case is about 28 days, leaving about 2 for the host being down.</summary>
    public const int NoClearAnswerDays = 2;

    /// <summary>When the stored YouTube data is due for deletion, or null while any YouTube token still works.
    /// The clock runs from the latest failure, so a token that dies after the other one gets its full grace.</summary>
    public static DateTimeOffset? DeletionDueAt(IReadOnlyCollection<DateTimeOffset?> refreshFailedSince) =>
        refreshFailedSince.Count > 0 && refreshFailedSince.All(f => f.HasValue)
            ? refreshFailedSince.Max()!.Value.AddDays(DeleteAfterDays)
            : null;
}
