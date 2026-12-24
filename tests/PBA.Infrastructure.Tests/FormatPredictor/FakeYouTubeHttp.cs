using System.Net;
using System.Text;
using System.Text.Json;
using Google.Apis.Http;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Stands in for Google's servers below the SDK. It is installed through Google's own HTTP factory, so the
/// SDK's retry layer (ConfigurableMessageHandler) sits above it and every request the SDK really sends is
/// counted. Bodies are hand-written to the shape of the API reference pages, with FIXTURE_ IDs only; no real
/// response is recorded.
/// </summary>
internal sealed class FakeYouTubeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    private readonly List<Uri> _requests = [];
    private readonly List<string?> _keyHeaders = [];

    public IReadOnlyList<Uri> Requests
    {
        get
        {
            lock (_requests)
            {
                return _requests.ToArray();
            }
        }
    }

    /// <summary>The x-goog-api-key header of each request, in order; null when a request had none.</summary>
    public IReadOnlyList<string?> KeyHeaders
    {
        get
        {
            lock (_requests)
            {
                return _keyHeaders.ToArray();
            }
        }
    }

    public static FakeYouTubeHandler Answer(HttpStatusCode status, string body, string mediaType = "application/json") =>
        new((_, _) => Task.FromResult(Response(status, body, mediaType)));

    public static FakeYouTubeHandler Ok(object body) => Answer(HttpStatusCode.OK, JsonSerializer.Serialize(body));

    public static FakeYouTubeHandler Error(int status, string? reason, string message = "Error.", string? detailReason = null) =>
        Answer((HttpStatusCode)status, ErrorBody(status, reason, message, detailReason));

    public static FakeYouTubeHandler Throws(Exception error) => new((_, _) => throw error);

    /// <summary>Never answers: only the SDK's own timeout, or the caller, can end the request.</summary>
    public static FakeYouTubeHandler Hanging() => new(async (_, ct) =>
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException("unreachable");
    });

    /// <summary>Fails the test if the client sends anything at all.</summary>
    public static FakeYouTubeHandler Forbidden() =>
        new((_, _) => throw new InvalidOperationException("No HTTP request may be sent in this test."));

    public static string ErrorBody(int status, string? reason, string message, string? detailReason)
    {
        var error = new Dictionary<string, object?>
        {
            ["code"] = status,
            ["message"] = message,
            ["errors"] = reason is null ? Array.Empty<object>() : [new { message, domain = "youtube.api", reason }],
        };
        if (detailReason is not null)
        {
            error["details"] = new object[]
            {
                new Dictionary<string, object> { ["@type"] = "type.googleapis.com/google.rpc.ErrorInfo",
                    ["reason"] = detailReason, ["domain"] = "googleapis.com" },
            };
        }

        return JsonSerializer.Serialize(new { error });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_requests)
        {
            _requests.Add(request.RequestUri!);
            _keyHeaders.Add(request.Headers.TryGetValues("x-goog-api-key", out var keys) ? string.Join(",", keys) : null);
        }

        return await respond(request, cancellationToken);
    }

    private static HttpResponseMessage Response(HttpStatusCode status, string body, string mediaType) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
}

/// <summary>Google's HTTP factory with the fake as its innermost handler.</summary>
internal sealed class FakeYouTubeHttpFactory(HttpMessageHandler handler) : HttpClientFactory
{
    protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => handler;
}
