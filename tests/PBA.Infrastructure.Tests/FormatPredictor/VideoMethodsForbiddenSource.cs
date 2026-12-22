using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Delegates search, channels and uploads to the inner source; the two video methods (the only ones that carry
/// views) count the call and throw. The count survives a step that swallows the exception, so a test can prove
/// a step never asked for views at all.
/// </summary>
internal sealed class VideoMethodsForbiddenSource(IPublicChannelDataSource inner) : IPublicChannelDataSource
{
    private int _videoCalls;

    public int VideoCalls => _videoCalls;

    public DataSource Source => inner.Source;

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct) =>
        inner.SearchVideosAsync(request, ct);

    public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        inner.GetChannelsAsync(ids, ct);

    public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct) =>
        inner.GetUploadsPageAsync(uploadsPlaylistId, pageToken, ct);

    public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        throw Forbidden();

    public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        throw Forbidden();

    private InvalidOperationException Forbidden()
    {
        Interlocked.Increment(ref _videoCalls);
        return new InvalidOperationException("discovery and enrolment must never read video stats or details");
    }
}
