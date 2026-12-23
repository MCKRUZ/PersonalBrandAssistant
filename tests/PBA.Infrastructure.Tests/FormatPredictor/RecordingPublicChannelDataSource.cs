using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// A pass-through decorator that logs every call (method, IDs or playlist, token) before forwarding it.
/// <see cref="BeforeCall"/> runs first and may throw, to make one channel's call fail.
/// </summary>
internal sealed class RecordingPublicChannelDataSource(IPublicChannelDataSource inner) : IPublicChannelDataSource
{
    private readonly List<string> _log = [];

    public DataSource Source => inner.Source;

    public IReadOnlyList<string> Log => [.. _log];

    public List<IReadOnlyList<string>> ChannelBatches { get; } = [];

    public List<string> UploadPlaylists { get; } = [];

    public List<IReadOnlyList<string>> StatsBatches { get; } = [];

    public List<IReadOnlyList<string>> DetailsBatches { get; } = [];

    public Action<string, string>? BeforeCall { get; set; }

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct)
    {
        Record("search", $"{request.Query}|{request.PageToken}");
        return inner.SearchVideosAsync(request, ct);
    }

    public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        ChannelBatches.Add([.. ids]);
        Record("channels", string.Join(",", ids));
        return inner.GetChannelsAsync(ids, ct);
    }

    public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct)
    {
        UploadPlaylists.Add(uploadsPlaylistId);
        Record("uploads", $"{uploadsPlaylistId}|{pageToken}");
        return inner.GetUploadsPageAsync(uploadsPlaylistId, pageToken, ct);
    }

    public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        StatsBatches.Add([.. ids]);
        Record("stats", string.Join(",", ids));
        return inner.GetVideoStatsAsync(ids, ct);
    }

    public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        DetailsBatches.Add([.. ids]);
        Record("details", string.Join(",", ids));
        return inner.GetVideoDetailsAsync(ids, ct);
    }

    private void Record(string method, string argument)
    {
        _log.Add($"{method}:{argument}");
        BeforeCall?.Invoke(method, argument);
    }
}
