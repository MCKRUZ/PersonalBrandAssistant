using System.Net;
using System.Text.Json;
using System.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Security;
using PBA.Infrastructure.Security.OAuthProviders;
using Xunit;

namespace PBA.Infrastructure.Tests.Security.OAuthProviders;

public class YouTubeOAuthProviderTests : IDisposable
{
    private readonly Mock<ITokenEncryptor> _encryptor = new();
    private readonly Mock<HttpMessageHandler> _httpHandler = new();
    private readonly HttpClient _httpClient;
    private readonly IHttpClientFactory _httpClientFactory;

    private readonly YouTubeOAuthOptions _options = new()
    {
        Enabled = true,
        ClientId = "yt-client-id",
        ClientSecret = "yt-client-secret",
        RedirectUri = "https://localhost:5001/api/auth/youtube/callback",
        ApiKey = "yt-api-key"
    };

    public YouTubeOAuthProviderTests()
    {
        _encryptor.Setup(e => e.Decrypt(It.IsAny<string>())).Returns((string s) => s.Replace("encrypted:", ""));
        _httpClient = new HttpClient(_httpHandler.Object);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(_httpClient);
        _httpClientFactory = factory.Object;
    }

    private YouTubeOAuthProvider CreateProvider() => new(
        _httpClientFactory, Options.Create(_options), _encryptor.Object, NullLogger<YouTubeOAuthProvider>.Instance);

    private Func<string?> SetupJson(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        string? capturedBody = null;
        _httpHandler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns<HttpRequestMessage, CancellationToken>(async (req, _) =>
            {
                capturedBody = req.Content is not null ? await req.Content.ReadAsStringAsync() : null;
                return new HttpResponseMessage(status)
                {
                    Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
                };
            });
        return () => capturedBody;
    }

    private void SetupThrow() =>
        _httpHandler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("network down"));

    [Fact]
    public void BuildAuthorization_ForAnalytics_AsksOnlyForReadScopes()
    {
        var request = CreateProvider().BuildAuthorization("STATE1", CredentialPurpose.Analytics);

        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth", request.Url);
        var q = HttpUtility.ParseQueryString(new Uri(request.Url).Query);
        Assert.Contains("yt-analytics.readonly", q["scope"]);
        Assert.Contains("youtube.readonly", q["scope"]);
        // The reason the two purposes have separate scope sets at all: a token that only ever reads
        // numbers must not also be able to put a video on the channel.
        Assert.DoesNotContain("youtube.upload", q["scope"]);
        Assert.Equal(_options.RedirectUri, q["redirect_uri"]);
        Assert.Equal("offline", q["access_type"]);
        // Both values matter. consent guarantees a refresh token; select_account forces Google to
        // show the channel chooser, without which an already-signed-in browser silently re-grants
        // whichever channel it used last — this account owns two under the same display name.
        Assert.Equal("select_account consent", q["prompt"]);
        Assert.Equal("STATE1", q["state"]);
        Assert.Null(request.Additions.CodeVerifier);
    }

    [Fact]
    public void BuildAuthorization_ForPublishing_AsksForUploadScope()
    {
        var request = CreateProvider().BuildAuthorization("STATE1", CredentialPurpose.Publishing);

        var q = HttpUtility.ParseQueryString(new Uri(request.Url).Query);
        Assert.Contains("youtube.upload", q["scope"]);
        // Scheduling a video sets its publish time, which is a write to the video's status and not
        // covered by the upload scope on its own.
        Assert.Contains("https://www.googleapis.com/auth/youtube", q["scope"]);
        Assert.DoesNotContain("yt-analytics.readonly", q["scope"]);
    }

    [Fact]
    public async Task ExchangeCode_MapsTokenResponseToOAuthTokenResult()
    {
        SetupJson(JsonSerializer.Serialize(new
        {
            access_token = "yt-access", refresh_token = "yt-refresh", expires_in = 3600
        }));

        var result = await CreateProvider().ExchangeCodeAsync("code", new OAuthStateEntry(Platform.YouTube), CancellationToken.None);

        Assert.Equal("yt-access", result.AccessToken);
        Assert.Equal("yt-refresh", result.RefreshToken);
        Assert.Equal(3600, result.ExpiresIn);
    }

    [Fact]
    public async Task RefreshAsync_UsesRefreshToken()
    {
        var body = SetupJson(JsonSerializer.Serialize(new { access_token = "yt-new-access", expires_in = 3600 }));
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var result = await CreateProvider().RefreshAsync(credential, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("yt-new-access", result.Tokens!.AccessToken);
        Assert.Contains("grant_type=refresh_token", body());
        Assert.Contains("refresh_token=yt-refresh", body());
    }

    [Fact]
    public async Task RefreshAsync_MapsRevokedSignal_ToRefreshFailureReasonRevoked()
    {
        SetupJson("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest);
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var result = await CreateProvider().RefreshAsync(credential, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(RefreshFailureReason.Revoked, result.FailureReason);
    }

    [Fact]
    public async Task RefreshAsync_MapsNetworkError_ToRefreshFailureReasonTransient()
    {
        SetupThrow();
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var result = await CreateProvider().RefreshAsync(credential, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(RefreshFailureReason.Transient, result.FailureReason);
    }

    [Fact]
    public async Task RefreshAsync_400WithoutInvalidGrant_MapsToTransient()
    {
        // SAFETY direction: a non-revoked error must NOT deactivate a still-valid credential.
        SetupJson("{\"error\":\"rate_limit_exceeded\"}", HttpStatusCode.BadRequest);
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var result = await CreateProvider().RefreshAsync(credential, CancellationToken.None);

        Assert.Equal(RefreshFailureReason.Transient, result.FailureReason);
    }

    [Fact]
    public async Task RefreshAsync_MalformedSuccessBody_MapsToTransient()
    {
        SetupJson("{ not json", HttpStatusCode.OK);
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var result = await CreateProvider().RefreshAsync(credential, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(RefreshFailureReason.Transient, result.FailureReason);
    }

    [Fact]
    public async Task RefreshAsync_MapsServerError_ToRefreshFailureReasonTransient()
    {
        SetupJson("{\"error\":\"backend\"}", HttpStatusCode.ServiceUnavailable);
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var result = await CreateProvider().RefreshAsync(credential, CancellationToken.None);

        Assert.Equal(RefreshFailureReason.Transient, result.FailureReason);
    }

    [Fact]
    public void NeedsRefresh_ReturnsTrue_WithinProviderLeadTime()
    {
        var provider = CreateProvider();
        var now = DateTimeOffset.UtcNow;
        var credential = new PlatformCredential { Platform = Platform.YouTube, AccessTokenExpiresAt = now.AddMinutes(30) };

        Assert.True(provider.NeedsRefresh(credential, now));   // within 1h lead
        credential.AccessTokenExpiresAt = now.AddHours(5);
        Assert.False(provider.NeedsRefresh(credential, now));
    }

    // Developer Policies III.D.2: a revoke option in the client must revoke the token with Google right away.
    // Google's revoke endpoint takes either token; revoking the refresh token ends the whole grant.
    private (Func<Uri?> Uri, Func<string?> Body) SetupRevoke(HttpStatusCode status, string json = "{}")
    {
        Uri? uri = null;
        string? body = null;
        _httpHandler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns<HttpRequestMessage, CancellationToken>(async (req, _) =>
            {
                uri = req.RequestUri;
                body = req.Content is not null ? await req.Content.ReadAsStringAsync() : null;
                return new HttpResponseMessage(status)
                {
                    Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
                };
            });
        return (() => uri, () => body);
    }

    [Fact]
    public async Task RevokeAsync_Accepted_PostsTheRefreshTokenToGooglesRevokeEndpoint()
    {
        var (uri, body) = SetupRevoke(HttpStatusCode.OK);
        var credential = new PlatformCredential
        {
            Platform = Platform.YouTube, EncryptedAccessToken = "encrypted:yt-access", EncryptedRefreshToken = "encrypted:yt-refresh"
        };

        var outcome = await CreateProvider().RevokeAsync(credential, CancellationToken.None);

        Assert.Equal(TokenRevokeOutcome.Revoked, outcome);
        Assert.Equal("https://oauth2.googleapis.com/revoke", uri()!.GetLeftPart(UriPartial.Path));
        Assert.Equal("yt-refresh", HttpUtility.ParseQueryString(body()!)["token"]);
    }

    [Fact]
    public async Task RevokeAsync_NoRefreshToken_RevokesTheAccessToken()
    {
        var (_, body) = SetupRevoke(HttpStatusCode.OK);
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedAccessToken = "encrypted:yt-access" };

        var outcome = await CreateProvider().RevokeAsync(credential, CancellationToken.None);

        Assert.Equal(TokenRevokeOutcome.Revoked, outcome);
        Assert.Equal("yt-access", HttpUtility.ParseQueryString(body()!)["token"]);
    }

    [Fact]
    public async Task RevokeAsync_GoogleNoLongerHonoursTheToken_ReturnsAlreadyInvalid()
    {
        SetupRevoke(HttpStatusCode.BadRequest, "{\"error\":\"invalid_token\",\"error_description\":\"Token expired or revoked\"}");
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var outcome = await CreateProvider().RevokeAsync(credential, CancellationToken.None);

        Assert.Equal(TokenRevokeOutcome.AlreadyInvalid, outcome);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{\"error\":\"backend\"}")]
    [InlineData(HttpStatusCode.TooManyRequests, "{}")]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"invalid_request\"}")]
    public async Task RevokeAsync_GoogleCannotConfirm_ReturnsFailed(HttpStatusCode status, string json)
    {
        SetupRevoke(status, json);
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var outcome = await CreateProvider().RevokeAsync(credential, CancellationToken.None);

        Assert.Equal(TokenRevokeOutcome.Failed, outcome);
    }

    [Fact]
    public async Task RevokeAsync_NetworkDown_ReturnsFailed()
    {
        SetupThrow();
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "encrypted:yt-refresh" };

        var outcome = await CreateProvider().RevokeAsync(credential, CancellationToken.None);

        Assert.Equal(TokenRevokeOutcome.Failed, outcome);
    }

    [Fact]
    public async Task RevokeAsync_NoTokenStored_ReturnsAlreadyInvalidWithoutCallingGoogle()
    {
        var (uri, _) = SetupRevoke(HttpStatusCode.OK);
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedAccessToken = "" };

        var outcome = await CreateProvider().RevokeAsync(credential, CancellationToken.None);

        Assert.Equal(TokenRevokeOutcome.AlreadyInvalid, outcome);
        Assert.Null(uri());
    }

    public void Dispose() => _httpClient.Dispose();

    [Fact]
    public async Task RevokeAsync_StoredTokenCannotBeDecrypted_ReturnsUnreadableWithoutCallingGoogle()
    {
        var (uri, _) = SetupRevoke(HttpStatusCode.OK);
        _encryptor.Setup(e => e.Decrypt(It.IsAny<string>())).Throws(new FormatException("bad base64"));
        var credential = new PlatformCredential { Platform = Platform.YouTube, EncryptedRefreshToken = "not-base64" };

        var outcome = await CreateProvider().RevokeAsync(credential, CancellationToken.None);

        Assert.Equal(TokenRevokeOutcome.Unreadable, outcome);
        Assert.Null(uri());
    }
}
