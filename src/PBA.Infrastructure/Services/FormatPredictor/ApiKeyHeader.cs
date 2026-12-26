using Google.Apis.Http;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Sends the API key in Google's <c>x-goog-api-key</c> header on every request the live client's service makes, in
/// place of the SDK's <c>key=</c> query parameter, so the key is never part of a URL that a log, trace or proxy
/// could record. It also turns the SDK's own request logging off, whatever logger a future change registers.
/// </summary>
internal sealed class ApiKeyHeader(string apiKey) : IConfigurableHttpClientInitializer, IHttpExecuteInterceptor
{
    public const string HeaderName = "x-goog-api-key";

    public void Initialize(ConfigurableHttpClient httpClient)
    {
        httpClient.MessageHandler.LogEvents = ConfigurableMessageHandler.LogEventType.None;
        httpClient.MessageHandler.AddExecuteInterceptor(this);
    }

    public Task InterceptAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Remove(HeaderName);
        request.Headers.Add(HeaderName, apiKey);
        return Task.CompletedTask;
    }
}
