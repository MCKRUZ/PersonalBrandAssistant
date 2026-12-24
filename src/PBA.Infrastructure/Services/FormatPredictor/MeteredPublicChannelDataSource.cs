using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Reserves each call's quota cost before calling the inner source, then records how the call ended.
/// Transparent except for refusals: the inner result is returned unchanged.
/// </summary>
public sealed class MeteredPublicChannelDataSource(
    IPublicChannelDataSource inner,
    IQuotaGuard guard,
    PerMinutePacer pacer,
    ILogger<MeteredPublicChannelDataSource> logger) : IPublicChannelDataSource
{
    private const int SearchCost = 1;   // search.list: one call in the Search bucket
    private const int ChannelsCost = 1; // channels.list: one unit in the Shared bucket
    private const int UploadsCost = 1;  // playlistItems.list: one unit in the Shared bucket
    private const int VideoStatsCost = 1; // videos.batchGetStats: one call in the BatchGetStats bucket
    private const int VideoDetailsCost = 1; // videos.list: one unit in the Shared bucket, up to 50 ids

    /// <summary>The wrapped source, for the composition test.</summary>
    internal IPublicChannelDataSource Inner => inner;

    public DataSource Source => inner.Source;

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct) =>
        MeterAsync(QuotaBucket.Search, "search.list", SearchCost, c => inner.SearchVideosAsync(request, c), ct);

    public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        MeterAsync(QuotaBucket.Shared, "channels.list", ChannelsCost, c => inner.GetChannelsAsync(ids, c), ct);

    public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct) =>
        MeterAsync(QuotaBucket.Shared, "playlistItems.list", UploadsCost,
            c => inner.GetUploadsPageAsync(uploadsPlaylistId, pageToken, c), ct);

    public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        MeterAsync(QuotaBucket.BatchGetStats, "videos.batchGetStats", VideoStatsCost, c => inner.GetVideoStatsAsync(ids, c), ct);

    public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        MeterAsync(QuotaBucket.Shared, "videos.list", VideoDetailsCost, c => inner.GetVideoDetailsAsync(ids, c), ct);

    private async Task<Result<T>> MeterAsync<T>(
        QuotaBucket bucket, string method, int units, Func<CancellationToken, Task<Result<T>>> call, CancellationToken ct)
    {
        if (bucket == QuotaBucket.BatchGetStats)
        {
            // Paced outside the guard: its semaphore serialises every bucket, so waiting inside it would stall
            // Search and Shared.
            await pacer.WaitAsync(ct);
        }

        var reservation = await guard.ReserveAsync(bucket, method, units, inner.Source, ct);
        if (!reservation.IsSuccess)
        {
            return Result<T>.Fail([.. reservation.Errors]);
        }

        Result<T> result;
        try
        {
            result = await call(ct);
        }
        catch
        {
            // None, so a cancelled call still leaves a terminal row; it counts toward the ceiling either way.
            // A failed ledger write is logged, not thrown, so the caller still sees why the call failed.
            try
            {
                await guard.CompleteAsync(reservation.Value, QuotaCallOutcome.Failed, CancellationToken.None);
            }
            catch (Exception ledgerError)
            {
                logger.LogError(ledgerError, "Could not mark ledger row {Id} for {Method} as failed; it stays Reserved and still counts",
                    reservation.Value, method);
            }

            throw;
        }

        var outcome = OutcomeOf(result);
        if (outcome == QuotaCallOutcome.QuotaExceeded)
        {
            logger.LogWarning("YouTube reported quotaExceeded on {Method}; bucket {Bucket} is closed for the rest of the quota day",
                method, bucket);
        }

        await guard.CompleteAsync(reservation.Value, outcome, CancellationToken.None);
        return result;
    }

    // RateLimited is its own outcome, not QuotaExceeded: the call failed but the bucket stays open.
    private static QuotaCallOutcome OutcomeOf(Result result) => PublicChannelErrorCodes.CodeOf(result) switch
    {
        null => QuotaCallOutcome.Succeeded,
        PublicChannelErrorCodes.QuotaExceeded => QuotaCallOutcome.QuotaExceeded,
        PublicChannelErrorCodes.RateLimited => QuotaCallOutcome.RateLimited,
        _ => QuotaCallOutcome.Failed,
    };
}
