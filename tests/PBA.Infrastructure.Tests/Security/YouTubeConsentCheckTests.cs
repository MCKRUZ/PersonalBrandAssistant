using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Security;
using Xunit;

namespace PBA.Infrastructure.Tests.Security;

// Developer Policies III.D.2, second half: when the owner revokes access on Google's own page, PBA must notice
// (tokens that can no longer be refreshed) and delete the YouTube data stored under that consent within
// 30 calendar days. PBA deletes 25 days after the last stored token stopped refreshing, unless the owner reconnects.
public class YouTubeConsentCheckTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 6, 0, 0, TimeSpan.Zero);

    private readonly string _dbName = Guid.NewGuid().ToString();
    private readonly ApplicationDbContext _db;

    public YouTubeConsentCheckTests() => _db = NewContext();

    private ApplicationDbContext NewContext() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(_dbName).Options);

    private sealed class FakeEncryptor : ITokenEncryptor
    {
        public string Encrypt(string plaintext) => "enc:" + plaintext;
        public string Decrypt(string ciphertext) => ciphertext.StartsWith("enc:", StringComparison.Ordinal)
            ? ciphertext[4..]
            : throw new CryptographicException("not ours");
    }

    private sealed class FakeProvider(Func<PlatformCredential, OAuthRefreshResult> refresh) : IOAuthProvider
    {
        public List<Guid> Probed { get; } = [];
        public Platform Platform => Platform.YouTube;

        public Task<OAuthRefreshResult> RefreshAsync(PlatformCredential credential, CancellationToken ct)
        {
            Probed.Add(credential.Id);
            return Task.FromResult(refresh(credential));
        }

        public AuthorizationRequest BuildAuthorization(string state, CredentialPurpose purpose) => throw new NotSupportedException();
        public Task<OAuthTokenResult> ExchangeCodeAsync(string code, OAuthStateEntry state, CancellationToken ct) => throw new NotSupportedException();
        public bool NeedsRefresh(PlatformCredential credential, DateTimeOffset now) => throw new NotSupportedException();
    }

    private static OAuthRefreshResult Revoked() => OAuthRefreshResult.Fail(RefreshFailureReason.Revoked, "invalid_grant");
    private static OAuthRefreshResult Transient() => OAuthRefreshResult.Fail(RefreshFailureReason.Transient, "503");
    private static OAuthRefreshResult Refreshed(string? newRefresh = null) =>
        OAuthRefreshResult.Success(new OAuthTokenResult("new-access", newRefresh, 3600, null, "scope"));

    private YouTubeConsentCheck Create(FakeProvider provider) =>
        new(_db, provider, new FakeEncryptor(), NullLogger<YouTubeConsentCheck>.Instance);

    private PlatformCredential AddCredential(
        CredentialPurpose purpose, DateTimeOffset? failingSince = null, bool active = true,
        Platform platform = Platform.YouTube, string? refreshToken = "enc:refresh")
    {
        var credential = new PlatformCredential
        {
            Platform = platform, Purpose = purpose, IsActive = active,
            EncryptedAccessToken = "enc:access", EncryptedRefreshToken = refreshToken,
            RefreshFailedSince = failingSince,
            // A healthy token is refreshed every 12 hours, so this is the usual age of its last good refresh.
            UpdatedAt = Now.AddHours(-12),
        };
        _db.PlatformCredentials.Add(credential);
        return credential;
    }

    private async Task AddYouTubeDataAsync()
    {
        _db.ChannelMetricSnapshots.AddRange(
            new ChannelMetricSnapshot { Platform = Platform.YouTube, SnapshotDate = new DateOnly(2026, 12, 1), Scope = SnapshotScope.Account, VideoId = "" },
            new ChannelMetricSnapshot { Platform = Platform.Instagram, SnapshotDate = new DateOnly(2026, 12, 1), Scope = SnapshotScope.Account, VideoId = "" });
        _db.ContentPlatformPublishes.AddRange(
            new ContentPlatformPublish { ContentId = Guid.NewGuid(), Platform = Platform.YouTube, Status = PublishStatus.Published, PlatformPostId = "VIDEO123", Views = 900 },
            new ContentPlatformPublish { ContentId = Guid.NewGuid(), Platform = Platform.Instagram, Status = PublishStatus.Published, PlatformPostId = "IG1", Views = 50 });
        await _db.SaveChangesAsync();
    }

    private PlatformCredential Reload(Guid id)
    {
        _db.ChangeTracker.Clear();
        return _db.PlatformCredentials.Single(c => c.Id == id);
    }

    [Fact]
    public async Task Run_TokenRevokedAtGoogle_StartsTheClockAtNow()
    {
        var credential = AddCredential(CredentialPurpose.Analytics);
        await _db.SaveChangesAsync();

        await Create(new FakeProvider(_ => Revoked())).RunAsync(Now, CancellationToken.None);

        Assert.Equal(Now, Reload(credential.Id).RefreshFailedSince);
    }

    [Fact]
    public async Task Run_StillRevokedOnALaterRun_KeepsTheFirstDate()
    {
        var firstFailure = Now.AddDays(-3);
        var credential = AddCredential(CredentialPurpose.Analytics, firstFailure);
        AddCredential(CredentialPurpose.Publishing);
        await _db.SaveChangesAsync();

        await Create(new FakeProvider(c => c.Id == credential.Id ? Revoked() : Refreshed())).RunAsync(Now, CancellationToken.None);

        Assert.Equal(firstFailure, Reload(credential.Id).RefreshFailedSince);
    }

    [Fact]
    public async Task Run_TransientFailure_NeitherStartsNorStopsTheClock()
    {
        var failingSince = Now.AddDays(-2);
        var marked = AddCredential(CredentialPurpose.Analytics, failingSince);
        var unmarked = AddCredential(CredentialPurpose.Publishing);
        await _db.SaveChangesAsync();

        await Create(new FakeProvider(_ => Transient())).RunAsync(Now, CancellationToken.None);

        Assert.Equal(failingSince, Reload(marked.Id).RefreshFailedSince);
        Assert.Null(Reload(unmarked.Id).RefreshFailedSince);
    }

    [Fact]
    public async Task Run_ProviderThrowsOnOneRow_TreatsItAsTransientAndStillChecksTheRest()
    {
        var throwing = AddCredential(CredentialPurpose.Publishing);
        var revoked = AddCredential(CredentialPurpose.Analytics);
        await _db.SaveChangesAsync();

        await Create(new FakeProvider(c => c.Id == throwing.Id ? throw new InvalidOperationException("boom") : Revoked()))
            .RunAsync(Now, CancellationToken.None);

        Assert.Null(Reload(throwing.Id).RefreshFailedSince);
        Assert.Equal(Now, Reload(revoked.Id).RefreshFailedSince);
    }

    [Fact]
    public async Task Run_NoStoredRefreshToken_StartsTheClockWithoutAskingGoogle()
    {
        var credential = AddCredential(CredentialPurpose.Analytics, refreshToken: null);
        await _db.SaveChangesAsync();
        var provider = new FakeProvider(_ => Refreshed());

        await Create(provider).RunAsync(Now, CancellationToken.None);

        Assert.Empty(provider.Probed);
        Assert.Equal(Now, Reload(credential.Id).RefreshFailedSince);
    }

    [Fact]
    public async Task Run_StoredTokenCannotBeDecrypted_StartsTheClock()
    {
        var credential = AddCredential(CredentialPurpose.Analytics);
        await _db.SaveChangesAsync();

        await Create(new FakeProvider(_ => throw new CryptographicException("bad key"))).RunAsync(Now, CancellationToken.None);

        Assert.Equal(Now, Reload(credential.Id).RefreshFailedSince);
    }

    [Fact]
    public async Task Run_RefreshSucceeds_SavesTheNewTokensAndStopsTheClock_WithoutReactivating()
    {
        var credential = AddCredential(CredentialPurpose.Analytics, Now.AddDays(-10), active: false);
        await _db.SaveChangesAsync();

        await Create(new FakeProvider(_ => Refreshed("rotated-refresh"))).RunAsync(Now, CancellationToken.None);

        var saved = Reload(credential.Id);
        Assert.Null(saved.RefreshFailedSince);
        Assert.Equal("enc:new-access", saved.EncryptedAccessToken);
        Assert.Equal("enc:rotated-refresh", saved.EncryptedRefreshToken);
        Assert.Equal(Now.AddSeconds(3600), saved.AccessTokenExpiresAt);
        Assert.False(saved.IsActive);
    }

    [Fact]
    public async Task Run_RefreshSucceedsWithoutANewRefreshToken_KeepsTheStoredOne()
    {
        var credential = AddCredential(CredentialPurpose.Analytics);
        await _db.SaveChangesAsync();

        await Create(new FakeProvider(_ => Refreshed())).RunAsync(Now, CancellationToken.None);

        Assert.Equal("enc:refresh", Reload(credential.Id).EncryptedRefreshToken);
    }

    [Fact]
    public async Task Run_OnlyProbesYouTubeCredentials_BothPurposesActiveOrNot()
    {
        var publishing = AddCredential(CredentialPurpose.Publishing, active: false);
        var analytics = AddCredential(CredentialPurpose.Analytics);
        var instagram = AddCredential(CredentialPurpose.Analytics, platform: Platform.Instagram);
        await _db.SaveChangesAsync();
        var provider = new FakeProvider(_ => Revoked());

        await Create(provider).RunAsync(Now, CancellationToken.None);

        Assert.Equal(new[] { publishing.Id, analytics.Id }.OrderBy(i => i), provider.Probed.OrderBy(i => i));
        Assert.Null(Reload(instagram.Id).RefreshFailedSince);
    }

    [Fact]
    public async Task Run_EveryTokenDeadPastTheDeadline_DeletesYouTubeDataAndLeavesOtherPlatforms()
    {
        AddCredential(CredentialPurpose.Analytics, Now.AddDays(-YouTubeConsentRules.DeleteAfterDays));
        AddCredential(CredentialPurpose.Publishing, Now.AddDays(-40), active: false);
        AddCredential(CredentialPurpose.Analytics, platform: Platform.Instagram);
        await AddYouTubeDataAsync();

        var result = await Create(new FakeProvider(_ => Revoked())).RunAsync(Now, CancellationToken.None);

        Assert.True(result.Purged);
        _db.ChangeTracker.Clear();
        Assert.DoesNotContain(_db.PlatformCredentials, c => c.Platform == Platform.YouTube);
        Assert.DoesNotContain(_db.ChannelMetricSnapshots, s => s.Platform == Platform.YouTube);
        var youTubePublish = _db.ContentPlatformPublishes.Single(p => p.Platform == Platform.YouTube);
        Assert.Null(youTubePublish.PlatformPostId);
        Assert.Equal(0, youTubePublish.Views);
        Assert.Single(_db.PlatformCredentials, c => c.Platform == Platform.Instagram);
        Assert.Single(_db.ChannelMetricSnapshots, s => s.Platform == Platform.Instagram);
        Assert.Equal("IG1", _db.ContentPlatformPublishes.Single(p => p.Platform == Platform.Instagram).PlatformPostId);
    }

    [Fact]
    public async Task Run_EveryTokenDeadButOneDayShortOfTheDeadline_DeletesNothing()
    {
        AddCredential(CredentialPurpose.Analytics, Now.AddDays(-YouTubeConsentRules.DeleteAfterDays + 1));
        await AddYouTubeDataAsync();

        var result = await Create(new FakeProvider(_ => Revoked())).RunAsync(Now, CancellationToken.None);

        Assert.False(result.Purged);
        Assert.Equal(Now.AddDays(1), result.DeletionDueAt);
        Assert.Contains(_db.ChannelMetricSnapshots, s => s.Platform == Platform.YouTube);
    }

    [Fact]
    public async Task Run_OneHealthyTokenBesideALongDeadOne_DeletesNothing()
    {
        AddCredential(CredentialPurpose.Publishing, Now.AddDays(-60), active: false);
        AddCredential(CredentialPurpose.Analytics);
        await AddYouTubeDataAsync();
        var dead = _db.PlatformCredentials.Local.Single(c => c.Purpose == CredentialPurpose.Publishing).Id;

        var result = await Create(new FakeProvider(c => c.Id == dead ? Revoked() : Refreshed())).RunAsync(Now, CancellationToken.None);

        Assert.False(result.Purged);
        Assert.Null(result.DeletionDueAt);
        Assert.Equal(2, _db.PlatformCredentials.Count(c => c.Platform == Platform.YouTube));
    }

    [Fact]
    public async Task Run_TokenPastTheDeadlineRefreshesOnTheFinalProbe_DeletesNothing()
    {
        var credential = AddCredential(CredentialPurpose.Analytics, Now.AddDays(-40));
        await AddYouTubeDataAsync();

        var result = await Create(new FakeProvider(_ => Refreshed())).RunAsync(Now, CancellationToken.None);

        Assert.False(result.Purged);
        Assert.Null(Reload(credential.Id).RefreshFailedSince);
        Assert.Contains(_db.ChannelMetricSnapshots, s => s.Platform == Platform.YouTube);
    }

    [Fact]
    public async Task Run_PastTheDeadlineButGoogleUnreachable_StillDeletes()
    {
        // A transient answer is not a successful refresh: it cannot hold data past the 30-day limit.
        AddCredential(CredentialPurpose.Analytics, Now.AddDays(-30));
        await AddYouTubeDataAsync();

        var result = await Create(new FakeProvider(_ => Transient())).RunAsync(Now, CancellationToken.None);

        Assert.True(result.Purged);
        Assert.DoesNotContain(_db.ChannelMetricSnapshots, s => s.Platform == Platform.YouTube);
    }

    [Fact]
    public async Task Run_OwnerReconnectsWhileTheFinalCheckIsRunning_DeletesNothing()
    {
        // The reconnect lands between this run reading the rows and deleting them; the new consent must survive.
        var credential = AddCredential(CredentialPurpose.Analytics, Now.AddDays(-30));
        await AddYouTubeDataAsync();
        var provider = new FakeProvider(c =>
        {
            using var other = NewContext();
            var row = other.PlatformCredentials.Single(r => r.Id == c.Id);
            row.RefreshFailedSince = null;
            row.EncryptedAccessToken = "enc:reconnected";
            other.SaveChanges();
            return Transient();
        });

        var result = await Create(provider).RunAsync(Now, CancellationToken.None);

        Assert.False(result.Purged);
        Assert.Equal("enc:reconnected", Reload(credential.Id).EncryptedAccessToken);
        Assert.Contains(_db.ChannelMetricSnapshots, s => s.Platform == Platform.YouTube);
    }

    [Fact]
    public async Task Run_GoogleKeepsGivingNoClearAnswerForDays_StartsTheClock()
    {
        // A deleted or misconfigured OAuth client looks "transient" forever; without this, a revocation on
        // Google's page would never be noticed and the data would be kept past the 30-day limit.
        var credential = AddCredential(CredentialPurpose.Analytics);
        credential.UpdatedAt = Now.AddDays(-YouTubeConsentRules.NoClearAnswerDays - 1);
        await _db.SaveChangesAsync();

        await Create(new FakeProvider(_ => Transient())).RunAsync(Now, CancellationToken.None);

        Assert.Equal(Now, Reload(credential.Id).RefreshFailedSince);
    }

    [Fact]
    public async Task Run_OldDeadTokenSeenForTheFirstTime_StartsTheClockTodayAndDeletesNothing()
    {
        // No backfill: a token that died before this check existed gets day 0 on its first run.
        var credential = AddCredential(CredentialPurpose.Analytics, active: false);
        credential.UpdatedAt = Now.AddDays(-90);
        await AddYouTubeDataAsync();

        var result = await Create(new FakeProvider(_ => Revoked())).RunAsync(Now, CancellationToken.None);

        Assert.False(result.Purged);
        Assert.Equal(Now, Reload(credential.Id).RefreshFailedSince);
        Assert.Equal(Now.AddDays(YouTubeConsentRules.DeleteAfterDays), result.DeletionDueAt);
    }

    [Fact]
    public async Task Run_NoYouTubeCredentials_DoesNothing()
    {
        await AddYouTubeDataAsync();
        var provider = new FakeProvider(_ => Revoked());

        var result = await Create(provider).RunAsync(Now, CancellationToken.None);

        Assert.Empty(provider.Probed);
        Assert.False(result.Purged);
        Assert.Contains(_db.ChannelMetricSnapshots, s => s.Platform == Platform.YouTube);
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }
}
