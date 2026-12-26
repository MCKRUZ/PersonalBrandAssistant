using Google;
using Google.Apis.Http;
using Google.Apis.Services;
using Google.Apis.Util;
using Google.Apis.YouTube.v3;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using GoogleHttpClientFactory = Google.Apis.Http.IHttpClientFactory;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The live public-data source: the YouTube Data API with an API key and no OAuth. It is never the owner's
/// <c>YouTubeApiClient</c>, which reads with the owner's token and <c>Mine = true</c>. Only the factory builds
/// it, inside the approval gate, the transient retry and the meter.
/// <list type="bullet">
/// <item>No hidden retries: the SDK's back-off is off, so each metered call is exactly one request.</item>
/// <item>Every failure comes back as a code (<see cref="YouTubeErrorMapping"/>); no exception reaches a
/// consumer except a cancellation the caller asked for. A timeout is a cancellation nobody asked for, so it
/// is <c>Transient</c>; anything else unexpected is <c>Upstream</c>, as the splitter would treat a throw.</item>
/// <item>The key travels in the <c>x-goog-api-key</c> header (<see cref="ApiKeyHeader"/>), never in the URL, so
/// nothing that records URLs can see it. The client logs no text Google wrote, and its service uses Google's own
/// HTTP factory rather than the app's logged HttpClient pipeline.</item>
/// </list>
/// Internal, with a private service key, so nothing outside this assembly can reach Google past the gate.
/// </summary>
internal sealed class YouTubePublicChannelDataSource(
    YouTubeService service,
    ILogger<YouTubePublicChannelDataSource> logger) : IPublicChannelDataSource
{
    /// <summary>The key under which the container keeps this client's one <see cref="YouTubeService"/>, and the
    /// test seam for its HTTP factory. An object only this assembly holds, so no other code can resolve either.</summary>
    internal static readonly object ServiceKey = new();

    /// <summary>The API key's setting. The production compose file maps it from YOUTUBE_API_KEY.</summary>
    public const string ApiKeySetting = "Publishing:YouTube:ApiKey";

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private const int MaxIds = 50;
    private const int PageSize = 50;

    public DataSource Source => DataSource.YouTubeApi;

    /// <summary>Builds the service. The HTTP factory is a test seam; production passes null for Google's own.</summary>
    public static YouTubeService CreateService(string apiKey, GoogleHttpClientFactory? httpClientFactory, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        return new YouTubeService(new BaseClientService.Initializer
        {
            HttpClientInitializer = new ApiKeyHeader(apiKey),
            ApplicationName = "PBA-FormatPredictor",
            HttpClientFactory = httpClientFactory ?? new HttpClientFactory(),
            DefaultExponentialBackOffPolicy = ExponentialBackOffPolicy.None,
            HttpClientTimeout = timeout,
        });
    }

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct)
    {
        var call = service.Search.List(new Repeatable<string>(["snippet"]));
        call.Type = new Repeatable<string>(["video"]);
        call.Order = SearchResource.ListRequest.OrderEnum.Date;
        call.Q = request.Query;
        call.PublishedAfterDateTimeOffset = request.PublishedAfter;
        call.MaxResults = PageSize;
        call.PageToken = request.PageToken;
        return CallAsync("search.list", call.ExecuteAsync, r =>
        {
            var (hits, skipped) = YouTubePublicMappings.SearchHits(r);
            LogSkipped("search.list", skipped);
            return Result<SearchPage>.Success(new SearchPage(hits, r.NextPageToken));
        }, ct);
    }

    public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        BatchAsync("channels.list", ids, batch =>
        {
            var call = service.Channels.List(new Repeatable<string>(["snippet", "statistics", "contentDetails"]));
            call.Id = new Repeatable<string>(batch);
            call.MaxResults = MaxIds;
            return CallAsync("channels.list", call.ExecuteAsync, YouTubePublicMappings.Channels, ct);
        });

    public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct)
    {
        var call = service.PlaylistItems.List(new Repeatable<string>(["contentDetails"]));
        call.PlaylistId = uploadsPlaylistId;
        call.MaxResults = PageSize;
        call.PageToken = pageToken;
        return CallAsync("playlistItems.list", call.ExecuteAsync, r =>
        {
            var (items, skipped) = YouTubePublicMappings.Uploads(r);
            LogSkipped("playlistItems.list", skipped);
            return Result<UploadsPage>.Success(new UploadsPage(items, r.NextPageToken));
        }, ct);
    }

    public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        BatchAsync("videos.batchGetStats", ids, batch =>
        {
            var call = service.Videos.BatchGetStats();
            call.Id = new Repeatable<string>(batch);
            call.Part = new Repeatable<string>(["id", "snippet", "statistics", "contentDetails"]);
            return CallAsync("videos.batchGetStats", call.ExecuteAsync, YouTubePublicMappings.Stats, ct);
        });

    public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        BatchAsync("videos.list", ids, batch =>
        {
            var call = service.Videos.List(new Repeatable<string>(["snippet", "status"]));
            call.Id = new Repeatable<string>(batch);
            call.MaxResults = MaxIds;
            return CallAsync("videos.list", call.ExecuteAsync, YouTubePublicMappings.Details, ct);
        });

    // As the fixture does: no IDs is an empty answer with no request, and more than 50 is refused.
    private static Task<Result<IReadOnlyList<T>>> BatchAsync<T>(
        string method, IReadOnlyList<string> ids, Func<IReadOnlyList<string>, Task<Result<IReadOnlyList<T>>>> send)
    {
        var distinct = ids.Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0)
        {
            return Task.FromResult(Result<IReadOnlyList<T>>.Success([]));
        }

        return distinct.Count > MaxIds
            ? Task.FromResult(PublicChannelErrorCodes.Failure<IReadOnlyList<T>>(
                PublicChannelErrorCodes.Upstream, $"{method} accepts at most {MaxIds} ids"))
            : send(distinct);
    }

    private async Task<Result<T>> CallAsync<TResponse, T>(
        string method,
        Func<CancellationToken, Task<TResponse>> execute,
        Func<TResponse, Result<T>> map,
        CancellationToken ct)
    {
        TResponse response;
        try
        {
            response = await execute(ct);
        }
        catch (GoogleApiException ex)
        {
            var (code, detail) = YouTubeErrorMapping.FromGoogle(ex, method);
            return Failed<T>(code, detail);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failed<T>(PublicChannelErrorCodes.Transient, $"{method} timed out");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or Newtonsoft.Json.JsonException)
        {
            // The type only: a network or parse message can carry the URL or the body.
            return Failed<T>(PublicChannelErrorCodes.Transient, $"{method} failed: {ex.GetType().Name}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed<T>(PublicChannelErrorCodes.Upstream, $"{method} failed: {ex.GetType().Name}");
        }

        try
        {
            return map(response);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A value the record can't hold, such as a count past long.MaxValue.
            return Failed<T>(PublicChannelErrorCodes.Upstream, $"{method} answer unreadable: {ex.GetType().Name}");
        }
    }

    private Result<T> Failed<T>(string code, string detail)
    {
        logger.LogWarning("YouTube public call {Detail}; code {Code}", detail, code);
        return PublicChannelErrorCodes.Failure<T>(code, detail);
    }

    private void LogSkipped(string method, int skipped)
    {
        if (skipped > 0)
        {
            logger.LogInformation("{Method} listed {Count} items without the facts a record needs; skipped", method, skipped);
        }
    }
}
