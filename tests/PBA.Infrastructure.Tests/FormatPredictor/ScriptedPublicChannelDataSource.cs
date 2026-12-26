using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// A hand-written fake data source. Each method returns what its delegate says (by default an empty
/// success) and counts its calls. <see cref="DuringCall"/> runs inside every call before it returns,
/// so a test can look at the database while the "upstream" call is in flight.
/// </summary>
internal sealed class ScriptedPublicChannelDataSource(DataSource source = DataSource.Fixture) : IPublicChannelDataSource
{
    private int _searchCalls;
    private int _channelsCalls;
    private int _uploadsCalls;
    private int _videoStatsCalls;
    private int _videoDetailsCalls;

    public DataSource Source { get; } = source;

    public Func<SearchRequest, Task<Result<SearchPage>>> OnSearch { get; set; } =
        _ => Task.FromResult(Result<SearchPage>.Success(new SearchPage([], null)));

    public Func<IReadOnlyList<string>, Task<Result<IReadOnlyList<ChannelFacts>>>> OnGetChannels { get; set; } =
        _ => Task.FromResult(Result<IReadOnlyList<ChannelFacts>>.Success([]));

    public Func<string, string?, Task<Result<UploadsPage>>> OnGetUploads { get; set; } =
        (_, _) => Task.FromResult(Result<UploadsPage>.Success(new UploadsPage([], null)));

    public Func<IReadOnlyList<string>, Task<Result<IReadOnlyList<VideoStats>>>> OnGetVideoStats { get; set; } =
        _ => Task.FromResult(Result<IReadOnlyList<VideoStats>>.Success([]));

    public Func<IReadOnlyList<string>, Task<Result<IReadOnlyList<VideoDetails>>>> OnGetVideoDetails { get; set; } =
        _ => Task.FromResult(Result<IReadOnlyList<VideoDetails>>.Success([]));

    public Func<Task>? DuringCall { get; set; }

    public int SearchCalls => _searchCalls;
    public int ChannelsCalls => _channelsCalls;
    public int UploadsCalls => _uploadsCalls;
    public int VideoStatsCalls => _videoStatsCalls;
    public int VideoDetailsCalls => _videoDetailsCalls;

    /// <summary>Returns each result in turn, then keeps returning the last one.</summary>
    public static Func<Task<Result<T>>> Sequence<T>(params Result<T>[] results)
    {
        var index = 0;
        return () => Task.FromResult(results[Math.Min(Interlocked.Increment(ref index) - 1, results.Length - 1)]);
    }

    public async Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct)
    {
        Interlocked.Increment(ref _searchCalls);
        await RunHookAsync();
        return await OnSearch(request);
    }

    public async Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        Interlocked.Increment(ref _channelsCalls);
        await RunHookAsync();
        return await OnGetChannels(ids);
    }

    public async Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct)
    {
        Interlocked.Increment(ref _uploadsCalls);
        await RunHookAsync();
        return await OnGetUploads(uploadsPlaylistId, pageToken);
    }

    public async Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        Interlocked.Increment(ref _videoStatsCalls);
        await RunHookAsync();
        return await OnGetVideoStats(ids);
    }

    public async Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        Interlocked.Increment(ref _videoDetailsCalls);
        await RunHookAsync();
        return await OnGetVideoDetails(ids);
    }

    private Task RunHookAsync() => DuringCall?.Invoke() ?? Task.CompletedTask;
}
