using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Security;
using Xunit;

namespace PBA.Infrastructure.Tests.Security;

// Developer Policies III.D.2: when the owner revokes consent through PBA's own option, PBA must revoke the token
// with Google right away and then delete all Authorized Data stored under that consent within 7 calendar days.
public class YouTubeDisconnectorTests : IDisposable
{
    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class FakeRevoker(Func<PlatformCredential, TokenRevokeOutcome> outcomeFor) : ITokenRevoker
    {
        public FakeRevoker(TokenRevokeOutcome outcome) : this(_ => outcome) { }

        public List<Guid> Revoked { get; } = [];
        public Func<bool>? DataStillThere { get; set; }
        public bool DataWasThereAtEveryRevoke { get; private set; } = true;

        public Task<TokenRevokeOutcome> RevokeAsync(PlatformCredential credential, CancellationToken ct)
        {
            Revoked.Add(credential.Id);
            if (DataStillThere is not null && !DataStillThere())
                DataWasThereAtEveryRevoke = false;
            return Task.FromResult(outcomeFor(credential));
        }
    }

    private YouTubeDisconnector Create(ITokenRevoker revoker) =>
        new(_db, revoker, NullLogger<YouTubeDisconnector>.Instance);

    private static PlatformCredential Credential(Platform platform, CredentialPurpose purpose, bool active = true) => new()
    {
        Platform = platform, Purpose = purpose, IsActive = active,
        EncryptedAccessToken = "enc:access", EncryptedRefreshToken = "enc:refresh"
    };

    private static ChannelMetricSnapshot Snapshot(Platform platform, string videoId) => new()
    {
        Platform = platform, SnapshotDate = new DateOnly(2026, 12, 1), Scope = SnapshotScope.Video,
        VideoId = videoId, VideoTitle = "A title",
    };

    private static ContentPlatformPublish Publish(Platform platform, PublishStatus status) => new()
    {
        ContentId = Guid.NewGuid(), Platform = platform, Status = status,
        PlatformPostId = "VIDEO123", PublishedUrl = "https://youtu.be/VIDEO123",
        PublishedAt = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
        Likes = 5, Comments = 2, Shares = 1, Views = 900,
        MetricsRefreshedAt = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero),
        NextRetryAt = status == PublishStatus.Pending ? new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero) : null,
    };

    private async Task SeedAsync()
    {
        _db.PlatformCredentials.AddRange(
            Credential(Platform.YouTube, CredentialPurpose.Publishing),
            Credential(Platform.YouTube, CredentialPurpose.Analytics),
            Credential(Platform.Instagram, CredentialPurpose.Analytics));
        _db.ChannelMetricSnapshots.AddRange(
            Snapshot(Platform.YouTube, ""), Snapshot(Platform.YouTube, "VIDEO123"), Snapshot(Platform.Instagram, "IG1"));
        _db.ContentPlatformPublishes.AddRange(
            Publish(Platform.YouTube, PublishStatus.Published), Publish(Platform.Instagram, PublishStatus.Published));
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task Disconnect_RevokesEveryYouTubeTokenWithGoogle_BeforeDeletingAnything()
    {
        await SeedAsync();
        var revoker = new FakeRevoker(TokenRevokeOutcome.Revoked);
        revoker.DataStillThere = () => _db.ChannelMetricSnapshots.Any(s => s.Platform == Platform.YouTube);
        var youTubeIds = _db.PlatformCredentials.Where(c => c.Platform == Platform.YouTube).Select(c => c.Id).ToList();

        var result = await Create(revoker).DisconnectAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(youTubeIds.OrderBy(i => i), revoker.Revoked.OrderBy(i => i));
        Assert.True(revoker.DataWasThereAtEveryRevoke);
    }

    [Fact]
    public async Task Disconnect_DeletesYouTubeCredentialsAndStatistics_AndClearsYouTubeDataFromPublishes()
    {
        await SeedAsync();

        var result = await Create(new FakeRevoker(TokenRevokeOutcome.Revoked)).DisconnectAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value!.CredentialsDeleted);
        Assert.Equal(2, result.Value.SnapshotsDeleted);
        Assert.Equal(1, result.Value.PublishesCleared);
        Assert.False(await _db.PlatformCredentials.AnyAsync(c => c.Platform == Platform.YouTube));
        Assert.False(await _db.ChannelMetricSnapshots.AnyAsync(s => s.Platform == Platform.YouTube));
        var yt = await _db.ContentPlatformPublishes.SingleAsync(p => p.Platform == Platform.YouTube);
        Assert.Null(yt.PlatformPostId);
        Assert.Null(yt.PublishedUrl);
        Assert.Equal((0, 0, 0, 0), (yt.Likes, yt.Comments, yt.Shares, yt.Views));
        Assert.Null(yt.MetricsRefreshedAt);
        // PBA's own record that it published stays: it is not data obtained from YouTube.
        Assert.Equal(PublishStatus.Published, yt.Status);
        Assert.NotNull(yt.PublishedAt);
    }

    [Fact]
    public async Task Disconnect_LeavesEveryOtherPlatformAlone()
    {
        await SeedAsync();

        await Create(new FakeRevoker(TokenRevokeOutcome.Revoked)).DisconnectAsync(CancellationToken.None);

        Assert.True(await _db.PlatformCredentials.AnyAsync(c => c.Platform == Platform.Instagram));
        Assert.True(await _db.ChannelMetricSnapshots.AnyAsync(s => s.Platform == Platform.Instagram));
        var ig = await _db.ContentPlatformPublishes.SingleAsync(p => p.Platform == Platform.Instagram);
        Assert.Equal("VIDEO123", ig.PlatformPostId);
        Assert.Equal(900, ig.Views);
    }

    [Fact]
    public async Task Disconnect_GoogleCannotConfirm_DeletesNothingAndSaysSo()
    {
        await SeedAsync();

        var result = await Create(new FakeRevoker(TokenRevokeOutcome.Failed)).DisconnectAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("nothing was deleted", result.Errors.Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, await _db.PlatformCredentials.CountAsync(c => c.Platform == Platform.YouTube));
        Assert.Equal(2, await _db.ChannelMetricSnapshots.CountAsync(s => s.Platform == Platform.YouTube));
        Assert.Equal("VIDEO123", (await _db.ContentPlatformPublishes.SingleAsync(p => p.Platform == Platform.YouTube)).PlatformPostId);
    }

    [Fact]
    public async Task Disconnect_TokenAlreadyInvalidAtGoogle_StillDeletesTheData()
    {
        await SeedAsync();

        var result = await Create(new FakeRevoker(TokenRevokeOutcome.AlreadyInvalid)).DisconnectAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(await _db.PlatformCredentials.AnyAsync(c => c.Platform == Platform.YouTube));
        Assert.False(await _db.ChannelMetricSnapshots.AnyAsync(s => s.Platform == Platform.YouTube));
    }

    [Fact]
    public async Task Disconnect_InactiveYouTubeCredential_IsRevokedAndDeletedToo()
    {
        var inactive = Credential(Platform.YouTube, CredentialPurpose.Publishing, active: false);
        _db.PlatformCredentials.Add(inactive);
        await _db.SaveChangesAsync();
        var revoker = new FakeRevoker(TokenRevokeOutcome.Revoked);

        var result = await Create(revoker).DisconnectAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([inactive.Id], revoker.Revoked);
        Assert.False(await _db.PlatformCredentials.AnyAsync());
    }

    [Fact]
    public async Task Disconnect_YouTubePublishStillPending_IsMarkedFailedSoNothingRetriesWithoutAConnection()
    {
        _db.ContentPlatformPublishes.Add(Publish(Platform.YouTube, PublishStatus.Pending));
        await _db.SaveChangesAsync();

        await Create(new FakeRevoker(TokenRevokeOutcome.Revoked)).DisconnectAsync(CancellationToken.None);

        var p = await _db.ContentPlatformPublishes.SingleAsync();
        Assert.Equal(PublishStatus.Failed, p.Status);
        Assert.Null(p.NextRetryAt);
        Assert.Contains("YouTube was disconnected", p.ErrorMessage);
        Assert.Null(p.PlatformPostId);
    }

    [Fact]
    public async Task Disconnect_NothingStored_SucceedsWithNothingRemoved()
    {
        var result = await Create(new FakeRevoker(TokenRevokeOutcome.Failed)).DisconnectAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(new PBA.Application.Common.Models.YouTubeDisconnectSummary(0, 0, 0, RevokeAtGoogleNeeded: false), result.Value);
    }

    [Fact]
    public async Task Disconnect_OneTokenCannotBeConfirmed_StillTriesEveryOtherToken()
    {
        await SeedAsync();
        var revoker = new FakeRevoker(c => c.Purpose == CredentialPurpose.Publishing
            ? TokenRevokeOutcome.Failed
            : TokenRevokeOutcome.Revoked);

        var result = await Create(revoker).DisconnectAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(2, revoker.Revoked.Count);
        Assert.Equal(3, await _db.PlatformCredentials.CountAsync());
    }

    [Fact]
    public async Task Disconnect_StoredTokenCannotBeRead_DeletesTheDataAndSaysToRevokeOnGooglesPage()
    {
        await SeedAsync();

        var result = await Create(new FakeRevoker(TokenRevokeOutcome.Unreadable)).DisconnectAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value!.RevokeAtGoogleNeeded);
        Assert.Equal(0, await _db.PlatformCredentials.CountAsync(c => c.Platform == Platform.YouTube));
        Assert.Equal(0, await _db.ChannelMetricSnapshots.CountAsync(s => s.Platform == Platform.YouTube));
    }

    [Fact]
    public async Task Disconnect_ErrorTextFromYouTube_IsRemovedFromEveryYouTubePublish()
    {
        // Error messages can hold the channel title, id and handle, or Google's own error text.
        var failed = Publish(Platform.YouTube, PublishStatus.Failed);
        failed.ErrorMessage = "The YouTube credential is for channel My Channel (UC123, @me)";
        failed.NextRetryAt = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
        var published = Publish(Platform.YouTube, PublishStatus.Published);
        published.ErrorMessage = "YouTube upload did not complete: quotaExceeded";
        _db.ContentPlatformPublishes.AddRange(failed, published);
        await _db.SaveChangesAsync();

        await Create(new FakeRevoker(TokenRevokeOutcome.Revoked)).DisconnectAsync(CancellationToken.None);

        var rows = await _db.ContentPlatformPublishes.ToListAsync();
        Assert.All(rows, r => Assert.DoesNotContain("UC123", r.ErrorMessage ?? ""));
        Assert.All(rows, r => Assert.DoesNotContain("quotaExceeded", r.ErrorMessage ?? ""));
        Assert.All(rows, r => Assert.Null(r.NextRetryAt));
        Assert.Null(rows.Single(r => r.Status == PublishStatus.Published).ErrorMessage);
        Assert.Contains("YouTube was disconnected", rows.Single(r => r.Status == PublishStatus.Failed).ErrorMessage);
    }

    [Fact]
    public async Task Disconnect_RequestCancelledAfterGoogleRevoked_StillDeletesTheData()
    {
        // Once Google has revoked the token, giving up would leave PBA's copy with no live consent behind it.
        await SeedAsync();
        using var cts = new CancellationTokenSource();
        var revoker = new FakeRevoker(_ => { cts.Cancel(); return TokenRevokeOutcome.Revoked; });

        var result = await Create(revoker).DisconnectAsync(cts.Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, await _db.PlatformCredentials.CountAsync(c => c.Platform == Platform.YouTube));
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("database unavailable");
    }

    [Fact]
    public async Task Disconnect_DeletingFailsAfterGoogleRevoked_SaysAccessIsRevokedAndToDisconnectAgain()
    {
        var name = Guid.NewGuid().ToString();
        await using (var seed = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                         .UseInMemoryDatabase(name).Options))
        {
            seed.PlatformCredentials.Add(Credential(Platform.YouTube, CredentialPurpose.Publishing));
            await seed.SaveChangesAsync();
        }
        await using var failing = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(name).AddInterceptors(new FailingSave()).Options);
        var sut = new YouTubeDisconnector(failing, new FakeRevoker(TokenRevokeOutcome.Revoked), NullLogger<YouTubeDisconnector>.Instance);

        var result = await sut.DisconnectAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("Disconnect again", result.Errors.Single());
    }

    public void Dispose() => _db.Dispose();
}
