using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Security;

/// <summary>
/// Deletes the YouTube data PBA stores under the owner's consent: the given YouTube credentials, every YouTube
/// statistics snapshot, and the YouTube details on publish records. Shared by the in-app disconnect and the
/// 30-day check for consent revoked on Google's own page (Developer Policies III.D.2). It never contacts Google
/// and ignores cancellation, so a deletion that has started always finishes in one save.
/// </summary>
internal static class YouTubeDataEraser
{
    // reason starts the note left on affected publishes, e.g. "YouTube was disconnected".
    public static async Task<(int Snapshots, int Publishes)> EraseAsync(
        IAppDbContext db, IReadOnlyCollection<PlatformCredential> credentials, string reason)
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
            ClearYouTubeData(publish, reason);

        await db.SaveChangesAsync(CancellationToken.None);
        return (snapshots.Count, publishes.Count);
    }

    // Keeps PBA's own record that something was published and when; removes what came from YouTube,
    // including error text, which can hold the channel's title, id and handle or Google's own messages.
    private static void ClearYouTubeData(ContentPlatformPublish publish, string reason)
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
            publish.ErrorMessage = $"{reason} before this was published.";
        }
        else
        {
            publish.ErrorMessage = publish.Status == PublishStatus.Failed
                ? $"{reason}. The earlier error was deleted with the YouTube data."
                : null;
        }
    }
}
