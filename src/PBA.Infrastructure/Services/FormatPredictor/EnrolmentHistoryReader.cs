using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Reads a channel's public upload history for enrolment, page by page, up to the page limit. Only uploads
/// published before the decision time count: one published in between is a window video, not history. A quota, rate or
/// approval refusal comes back as a stop code; any other failure throws, so the caller records a failed attempt.
/// </summary>
public sealed class EnrolmentHistoryReader(IPublicChannelDataSource dataSource)
{
    public async Task<UploadHistory> ReadAsync(string playlistId, int maxPages, DateTimeOffset before, CancellationToken ct)
    {
        string? token = null;
        DateTimeOffset? first = null;
        long count = 0;
        var pages = 0;
        do
        {
            var page = await dataSource.GetUploadsPageAsync(playlistId, token, ct);
            if (!page.IsSuccess)
            {
                var code = PublicChannelErrorCodes.CodeOf(page);
                return IsStop(code)
                    ? new UploadHistory(null, 0, false, code)
                    : throw new UploadHistoryUnavailableException(code);
            }

            foreach (var item in page.Value!.Items.Where(i => i.VideoPublishedAt < before))
            {
                count++;
                first = first is null || item.VideoPublishedAt < first ? item.VideoPublishedAt : first;
            }

            token = page.Value.NextPageToken;
            pages++;
        }
        while (token is not null && pages < maxPages);

        return new UploadHistory(first, count, token is null, null);
    }

    // Stops are not attempts: a refusal says nothing about the channel in hand.
    public static bool IsStop(string? code) => code is PublicChannelErrorCodes.QuotaRefused
        or PublicChannelErrorCodes.QuotaExceeded or PublicChannelErrorCodes.RateLimited or PublicChannelErrorCodes.NotApproved;
}
