using System.Net;
using System.Text;
using System.Text.Json;
using static PBA.Infrastructure.Tests.FormatPredictor.OwnChannelCheckSafety;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// A fake YouTube that answers the own-channel check's every call, shaped to the API reference pages, with FIXTURE_
/// video IDs and no recorded response. Its switches plant the answers the check must refuse.
/// </summary>
internal sealed class OwnChannelRehearsalYouTube
{
    public const string RealKey = "FIXTURE_OWN_CHECK_KEY_q8Wd2Lp5Zr7Tn4";
    public const string Title = "FIXTURE_TITLE_THAT_MUST_NOT_BE_STORED";
    public const string Stranger = "UCFIXTURE_a_strangers_chan";

    public static readonly string[] OwnVideos = ["FIXTURE_V01", "FIXTURE_V02", "FIXTURE_V03"];

    public bool StrangerInSearch { get; init; }
    public bool UnusedIdAnswersAStrangersVideo { get; init; }
    public string ChannelAnswered { get; init; } = PinnedChannelId;
    public bool EndlessUploads { get; init; }
    public int WrongKeyStatus { get; init; } = 400;
    public string WrongKeyReason { get; init; } = "keyInvalid";
    public string? WrongKeyDetailReason { get; init; } = "API_KEY_INVALID";
    public string ListedDuration { get; init; } = "PT1M5S";
    public bool DurationsFail { get; init; }
    public bool DurationsTimeOut { get; init; }
    public bool DurationsEmpty { get; init; }
    public bool UnusedIdsFail { get; init; }

    public FakeYouTubeHandler Handler() => new((request, _) => Task.FromResult(Answer(request)));

    private HttpResponseMessage Answer(HttpRequestMessage request)
    {
        var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
        var query = Query(request.RequestUri);
        var key = request.Headers.TryGetValues("x-goog-api-key", out var keys) ? keys.Single() : null;
        if (key != RealKey)
        {
            return Error(WrongKeyStatus, WrongKeyReason, WrongKeyDetailReason);
        }

        var ids = query.GetValueOrDefault("id") ?? [];
        return path switch
        {
            _ when path.EndsWith("/channels", StringComparison.Ordinal) => Ok(new { items = new[] { Channel() } }),
            _ when path.EndsWith("/playlistItems", StringComparison.Ordinal) => Uploads(query["playlistId"].Single(), EndlessUploads),
            _ when path.EndsWith("/search", StringComparison.Ordinal) => Ok(new { items = new[] { SearchItem() } }),
            _ when path.EndsWith("videos:batchGetStats", StringComparison.Ordinal) => Stats(ids),
            _ when path.EndsWith("/videos", StringComparison.Ordinal) => Videos(ids, string.Join(",", query["part"])),
            _ => throw new InvalidOperationException("The check called a method the rehearsal doesn't know."),
        };
    }

    private object Channel() => new
    {
        id = ChannelAnswered,
        snippet = new { publishedAt = "2024-02-03T04:05:06Z" },
        statistics = new { subscriberCount = "1230", hiddenSubscriberCount = false, videoCount = "3" },
        contentDetails = new { relatedPlaylists = new { uploads = PinnedUploadsPlaylistId } },
    };

    private static HttpResponseMessage Uploads(string playlistId, bool endless) =>
        playlistId != PinnedUploadsPlaylistId
            ? Error(404, "playlistNotFound", null)
            : Ok(new
            {
                nextPageToken = endless ? "FIXTURE_NEXT_PAGE" : null,
                items = OwnVideos.Select(v => new
                {
                    contentDetails = new { videoId = v, videoPublishedAt = "2026-12-01T10:00:00Z" },
                }),
            });

    private object SearchItem() => new
    {
        id = new { kind = "youtube#video", videoId = OwnVideos[0] },
        snippet = new { channelId = StrangerInSearch ? Stranger : PinnedChannelId, title = Title },
    };

    private HttpResponseMessage Stats(IReadOnlyList<string> ids)
    {
        if (ids.Any(i => i.Contains('!')))
        {
            return Error(400, "invalidParameter", null);
        }

        if (UnusedIdsFail && ids.Any(i => !OwnVideos.Contains(i)))
        {
            return Error(500, "backendError", null);
        }

        var answered = ids.Where(i => OwnVideos.Contains(i) || UnusedIdAnswersAStrangersVideo);
        return Ok(new
        {
            items = answered.Select(i => new
            {
                id = i,
                snippet = new { publishTime = "2026-12-01T10:00:00Z" },
                statistics = new { viewCount = "57", likeCount = "4" },
                contentDetails = new { duration = "65.5s" },
            }),
        });
    }

    private HttpResponseMessage Videos(IReadOnlyList<string> ids, string part)
    {
        var own = ids.Where(OwnVideos.Contains).ToList();
        var durations = part.Contains("contentDetails", StringComparison.Ordinal);
        if (durations && DurationsTimeOut)
        {
            // What HttpClient throws when its own timeout fires: the caller's token is not cancelled.
            throw new TaskCanceledException("The request timed out.", new TimeoutException());
        }

        if (durations && DurationsFail)
        {
            return Error(500, "backendError", null);
        }

        return durations
            ? Ok(new { items = own.Where(_ => !DurationsEmpty).Select(i => new { id = i, contentDetails = new { duration = ListedDuration } }) })
            : Ok(new
            {
                items = own.Select(i => new
                {
                    id = i,
                    snippet = new { title = Title, categoryId = "28", channelId = PinnedChannelId },
                    status = new { madeForKids = false },
                }),
            });
    }

    private static Dictionary<string, List<string>> Query(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .GroupBy(p => Uri.UnescapeDataString(p[0]))
            .ToDictionary(g => g.Key, g => g.SelectMany(p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : "").Split(',')).ToList());

    private static HttpResponseMessage Ok(object body) => Json(HttpStatusCode.OK, JsonSerializer.Serialize(body));

    private static HttpResponseMessage Error(int status, string reason, string? detailReason) =>
        Json((HttpStatusCode)status, FakeYouTubeHandler.ErrorBody(status, reason, "Error.", detailReason));

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
