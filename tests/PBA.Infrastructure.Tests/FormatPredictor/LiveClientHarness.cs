using Google.Apis.YouTube.v3;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>The live client over a fake handler, with a log that a test can search for the key.</summary>
internal sealed class LiveClientHarness : IDisposable
{
    /// <summary>Not a real key. Long and distinctive, so a leak anywhere is easy to spot.</summary>
    public const string Key = "FIXTURE_KEY_aB3dE5gH7jK9mN1pQ3sT5vX7z";

    private readonly YouTubeService _service;

    public LiveClientHarness(FakeYouTubeHandler http, TimeSpan? timeout = null)
    {
        Http = http;
        _service = YouTubePublicChannelDataSource.CreateService(
            Key, new FakeYouTubeHttpFactory(http), timeout ?? YouTubePublicChannelDataSource.DefaultTimeout);
        Client = new YouTubePublicChannelDataSource(_service, Log);
    }

    public FakeYouTubeHandler Http { get; }

    public ListLogger<YouTubePublicChannelDataSource> Log { get; } = new();

    public YouTubePublicChannelDataSource Client { get; }

    /// <summary>The single request's query string, decoded into name and value pairs.</summary>
    public Dictionary<string, string> Query()
    {
        var uri = Assert.Single(Http.Requests);
        return uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .GroupBy(p => Uri.UnescapeDataString(p[0]))
            .ToDictionary(g => g.Key, g => string.Join(",", g.Select(p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""))));
    }

    public void Dispose() => _service.Dispose();
}
