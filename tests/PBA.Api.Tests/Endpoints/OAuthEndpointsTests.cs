using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PBA.Application.Common.Models;
using PBA.Domain.Common;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Api.Tests.Endpoints;

public class OAuthEndpointsTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly TestWebApplicationFactory _factory;

    public OAuthEndpointsTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task Authorize_LinkedIn_Returns302WithRedirectUrl()
    {
        var response = await _client.GetAsync("/api/auth/LinkedIn/authorize");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("oauth.test", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Authorize_UnsupportedPlatform_Returns400()
    {
        var response = await _client.GetAsync("/api/auth/Blog/authorize");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("YouTube")]
    [InlineData("Instagram")]
    [InlineData("TikTok")]
    public async Task Authorize_YouTubeInstagramTikTok_Returns302(string platform)
    {
        var response = await _client.GetAsync($"/api/auth/{platform}/authorize");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task Authorize_WithPurposeAnalytics_PassesAnalyticsPurpose()
    {
        var response = await _client.GetAsync("/api/auth/TikTok/authorize?purpose=analytics");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        // Only this test uses TikTok+analytics, so the verify is not coupled to other tests.
        _factory.OAuthServiceMock.Verify(x => x.GetAuthorizationUrlAsync(
            Platform.TikTok, CredentialPurpose.Analytics, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task Authorize_InvalidPurpose_Returns400()
    {
        var response = await _client.GetAsync("/api/auth/YouTube/authorize?purpose=bogus");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("LinkedIn")]
    [InlineData("Twitter")]
    public async Task Authorize_AnalyticsPurposeForPublishingPlatform_Returns400(string platform)
    {
        // Analytics OAuth is only valid for the analytics platforms; allowing it for a publishing platform
        // would let a read-only credential shadow the publishing one in Platform-only lookups.
        var response = await _client.GetAsync($"/api/auth/{platform}/authorize?purpose=analytics");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Callback_ValidCode_Returns302RedirectToFrontend()
    {
        var response = await _client.GetAsync("/api/auth/LinkedIn/callback?code=abc&state=valid");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("connected=LinkedIn", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Status_NotConfigured_ReturnsNotConfiguredStatus()
    {
        var response = await _client.GetAsync("/api/auth/Twitter/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("NotConfigured", body);
    }

    [Fact]
    public async Task Status_NothingStored_SaysNoCredentialIsStored()
    {
        var response = await _client.GetAsync("/api/auth/Twitter/status");

        Assert.Contains("\"hasStoredCredential\":false", await response.Content.ReadAsStringAsync());
    }

    // The owner must always be able to disconnect YouTube (Developer Policies III.D.2), even when the only
    // stored tokens were switched off after a failed refresh.
    [Fact]
    public async Task Status_OnlyInactiveYouTubeTokensStored_StillSaysACredentialIsStored()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = new[]
        {
            new PlatformCredential
            {
                Platform = Platform.YouTube, Purpose = CredentialPurpose.Publishing, IsActive = false,
                EncryptedAccessToken = "test"
            },
            new PlatformCredential
            {
                Platform = Platform.YouTube, Purpose = CredentialPurpose.Analytics, IsActive = false,
                EncryptedAccessToken = "test", AccessTokenExpiresAt = DateTimeOffset.UtcNow.AddHours(-2)
            },
        };
        db.PlatformCredentials.AddRange(rows);
        await db.SaveChangesAsync();

        try
        {
            var response = await _client.GetAsync("/api/auth/YouTube/status");

            Assert.Contains("\"hasStoredCredential\":true", await response.Content.ReadAsStringAsync());
        }
        finally
        {
            db.PlatformCredentials.RemoveRange(rows);
            await db.SaveChangesAsync();
        }
    }

    // Developer Policies III.D.2: once every YouTube token has stopped refreshing, the owner is told when PBA
    // will delete the YouTube data, so they can reconnect first.
    [Fact]
    public async Task Status_EveryYouTubeTokenFailing_SaysWhenTheDataWillBeDeleted()
    {
        var earlier = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var later = new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero);
        var (body, _) = await YouTubeStatusWithAsync(
            Row(CredentialPurpose.Publishing, earlier), Row(CredentialPurpose.Analytics, later));

        var dueAt = body.RootElement.GetProperty("deletionDueAt").GetDateTimeOffset();
        Assert.Equal(later.AddDays(YouTubeConsentRules.DeleteAfterDays), dueAt);
    }

    [Fact]
    public async Task Status_OneYouTubeTokenStillRefreshing_GivesNoDeletionDate()
    {
        var (body, _) = await YouTubeStatusWithAsync(
            Row(CredentialPurpose.Publishing, DateTimeOffset.UtcNow.AddDays(-20)), Row(CredentialPurpose.Analytics, null));

        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("deletionDueAt").ValueKind);
    }

    // Uploads use their own YouTube consent (different scopes from statistics), so the Settings card needs
    // to know when that one alone must be reconnected.
    [Theory]
    [InlineData(true, false, "Connected")]
    [InlineData(false, false, "NeedsReconnect")]
    [InlineData(true, true, "NeedsReconnect")]
    public async Task Status_YouTubeUploadConnection_ReportsItsOwnState(bool active, bool failing, string expected)
    {
        var uploads = new PlatformCredential
        {
            Platform = Platform.YouTube, Purpose = CredentialPurpose.Publishing, IsActive = active,
            EncryptedAccessToken = "test", RefreshFailedSince = failing ? DateTimeOffset.UtcNow.AddDays(-1) : null,
        };
        var (body, _) = await YouTubeStatusWithAsync(uploads, Row(CredentialPurpose.Analytics, null));

        Assert.Equal(expected, body.RootElement.GetProperty("uploads").GetString());
    }

    [Fact]
    public async Task Status_OldSwitchedOffUploadRowBesideAWorkingOne_SaysUploadsAreConnected()
    {
        var old = new PlatformCredential
        {
            Platform = Platform.YouTube, Purpose = CredentialPurpose.Publishing, IsActive = false, EncryptedAccessToken = "old",
        };
        var current = new PlatformCredential
        {
            Platform = Platform.YouTube, Purpose = CredentialPurpose.Publishing, IsActive = true, EncryptedAccessToken = "new",
        };
        var (body, _) = await YouTubeStatusWithAsync(old, current);

        Assert.Equal("Connected", body.RootElement.GetProperty("uploads").GetString());
    }

    [Fact]
    public async Task Status_NoYouTubeUploadConnectionStored_SaysUploadsAreNotConnected()
    {
        var (body, _) = await YouTubeStatusWithAsync(Row(CredentialPurpose.Analytics, null));

        Assert.Equal("NotConnected", body.RootElement.GetProperty("uploads").GetString());
    }

    [Fact]
    public async Task Status_OtherPlatform_GivesNoUploadState()
    {
        var response = await _client.GetAsync("/api/auth/Twitter/status");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("uploads").ValueKind);
    }

    private static PlatformCredential Row(CredentialPurpose purpose, DateTimeOffset? failingSince) => new()
    {
        Platform = Platform.YouTube, Purpose = purpose, IsActive = failingSince is null,
        EncryptedAccessToken = "test", RefreshFailedSince = failingSince,
    };

    private async Task<(JsonDocument Body, HttpStatusCode Status)> YouTubeStatusWithAsync(params PlatformCredential[] rows)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.PlatformCredentials.AddRange(rows);
        await db.SaveChangesAsync();
        try
        {
            var response = await _client.GetAsync("/api/auth/YouTube/status");
            return (JsonDocument.Parse(await response.Content.ReadAsStringAsync()), response.StatusCode);
        }
        finally
        {
            db.PlatformCredentials.RemoveRange(rows);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Status_ConnectedPlatform_ReturnsConnectedStatus()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.PlatformCredentials.Add(new PlatformCredential
        {
            Platform = Platform.LinkedIn,
            IsActive = true,
            EncryptedAccessToken = "test",
            AccessTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(30)
        });
        await db.SaveChangesAsync();

        var response = await _client.GetAsync("/api/auth/LinkedIn/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Connected", body);
    }

    [Fact]
    public async Task Delete_ConnectedPlatform_Returns200()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.PlatformCredentials.Add(new PlatformCredential
        {
            Platform = Platform.Medium,
            IsActive = true,
            EncryptedAccessToken = "test"
        });
        await db.SaveChangesAsync();

        var response = await _client.DeleteAsync("/api/auth/Medium");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Delete_NonexistentPlatform_Returns404()
    {
        var response = await _client.DeleteAsync("/api/auth/Substack");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_YouTube_RevokesAndDeletesThroughTheDisconnector_Returns200WithWhatWasRemoved()
    {
        _factory.YouTubeDisconnectorMock.Reset();
        _factory.YouTubeDisconnectorMock.Setup(d => d.DisconnectAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<YouTubeDisconnectSummary>.Success(new YouTubeDisconnectSummary(2, 40, 3, RevokeAtGoogleNeeded: false)));

        var response = await _client.DeleteAsync("/api/auth/youtube");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"credentialsDeleted\":2", body);
        Assert.Contains("\"snapshotsDeleted\":40", body);
        Assert.Contains("\"publishesCleared\":3", body);
        _factory.YouTubeDisconnectorMock.Verify(d => d.DisconnectAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Delete_YouTube_GoogleCannotConfirm_Returns502AndSaysNothingWasDeleted()
    {
        _factory.YouTubeDisconnectorMock.Reset();
        _factory.YouTubeDisconnectorMock.Setup(d => d.DisconnectAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<YouTubeDisconnectSummary>.Fail("Google could not confirm. Nothing was deleted."));

        var response = await _client.DeleteAsync("/api/auth/YouTube");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("Nothing was deleted", await response.Content.ReadAsStringAsync());
    }
}
