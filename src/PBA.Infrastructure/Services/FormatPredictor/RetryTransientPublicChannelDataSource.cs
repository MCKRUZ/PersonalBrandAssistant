using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The one place a <c>Transient</c> failure (a timeout, a network error, a 5xx) is retried: once, and only
/// while the caller hasn't cancelled. It sits between the gate and the meter, so each try is its own metered
/// call and ledger row. A second <c>Transient</c> goes back to the step, which stops (the code table); no
/// consumer retries on its own and nothing splits on an outage.
/// </summary>
public sealed class RetryTransientPublicChannelDataSource(IPublicChannelDataSource inner) : IPublicChannelDataSource
{
    internal IPublicChannelDataSource Inner => inner;

    public DataSource Source => inner.Source;

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct) =>
        RetryAsync(() => inner.SearchVideosAsync(request, ct), ct);

    public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        RetryAsync(() => inner.GetChannelsAsync(ids, ct), ct);

    public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct) =>
        RetryAsync(() => inner.GetUploadsPageAsync(uploadsPlaylistId, pageToken, ct), ct);

    public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        RetryAsync(() => inner.GetVideoStatsAsync(ids, ct), ct);

    public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        RetryAsync(() => inner.GetVideoDetailsAsync(ids, ct), ct);

    private static async Task<Result<T>> RetryAsync<T>(Func<Task<Result<T>>> call, CancellationToken ct)
    {
        var first = await call();
        return PublicChannelErrorCodes.CodeOf(first) == PublicChannelErrorCodes.Transient && !ct.IsCancellationRequested
            ? await call()
            : first;
    }
}
