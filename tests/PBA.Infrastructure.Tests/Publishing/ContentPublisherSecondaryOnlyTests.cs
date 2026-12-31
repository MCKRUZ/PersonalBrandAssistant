using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Publishing;
using Xunit;

namespace PBA.Infrastructure.Tests.Publishing;

/// <summary>
/// Posting to a platform other than the content's primary one must not use up the primary's own post:
/// the content stays where it was, and a held clip keeps its video, until the primary is out.
/// </summary>
public class ContentPublisherSecondaryOnlyTests : IDisposable
{
    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);
    private readonly Mock<IPlatformConnector> _youTube = new();
    private readonly Mock<IPlatformConnector> _instagram = new();
    private readonly Mock<IContentTransformer> _transformer = new();
    private readonly Mock<IMediaHost> _mediaHost = new();
    private readonly Mock<IPlatformCapabilityReader> _capabilities = new();

    public ContentPublisherSecondaryOnlyTests()
    {
        _transformer.Setup(t => t.TransformAsync(It.IsAny<Content>(), It.IsAny<Platform>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Content c, Platform _, CancellationToken _) => c.Body);
        _mediaHost.Setup(m => m.UploadAsync(
                It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new HostedMedia($"https://media.example.com/{Guid.NewGuid()}.mp4", "clip.mp4"));
        Answers(_youTube, true);
        Answers(_instagram, true);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task HeldClip_PostedToAnotherPlatformOnly_KeepsItsSlotAndItsVideo()
    {
        var clip = await SaveHeldClipAsync();

        var result = await CreatePublisher().PublishAsync(clip.Id, [Platform.Instagram], null, CancellationToken.None);

        Assert.Equal([new PlatformPublishOutcome(Platform.Instagram, true, "https://example.com/post", null)],
            result.SecondaryOutcomes);
        Assert.Equal(ContentStatus.Scheduled, clip.Status);
        Assert.Single(_db.HeldMedia);
        Assert.Null(clip.StagedMediaUrl);
        AssertPosted(_youTube, Times.Never());
        _mediaHost.Verify(m => m.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The clip lists both platforms, so its own job would send Instagram again if it did not look.
    [Fact]
    public async Task HeldClip_PostedToAnotherPlatformFirst_ThenItsJobPostsOnlyThePrimary()
    {
        var clip = await SaveHeldClipAsync();
        await CreatePublisher().PublishAsync(clip.Id, [Platform.Instagram], null, CancellationToken.None);

        await CreatePublisher().PublishAsync(clip.Id);

        AssertPosted(_youTube, Times.Once());
        AssertPosted(_instagram, Times.Once());
        _youTube.Verify(c => c.PublishAsync(
            It.Is<PlatformPublishRequest>(r => r.HostedMediaUrl != null), It.IsAny<CancellationToken>()));
        Assert.Equal(ContentStatus.Published, clip.Status);
        Assert.Empty(_db.HeldMedia);
    }

    // A failure can be an attempt that landed but answered late, so an unattended run must not repeat it.
    // A text post is repeated, as it always was.
    [Theory]
    [InlineData(ContentType.SocialClip, 1)]
    [InlineData(ContentType.LinkedInPost, 2)]
    public async Task SecondaryThatFailedBeforeTheJob_IsLeftToAPersonForAClip(ContentType type, int instagramAttempts)
    {
        var clip = await SaveHeldClipAsync(type);
        Answers(_instagram, false);
        await CreatePublisher().PublishAsync(clip.Id, [Platform.Instagram], null, CancellationToken.None);

        await CreatePublisher().PublishAsync(clip.Id);

        AssertPosted(_youTube, Times.Once());
        AssertPosted(_instagram, Times.Exactly(instagramAttempts));
        Assert.Equal(ContentStatus.Published, clip.Status);
    }

    [Fact]
    public async Task SecondaryThatFailedOnAClip_IsSentAgainWhenAPersonAsks()
    {
        var clip = await SaveHeldClipAsync();
        Answers(_instagram, false);
        await CreatePublisher().PublishAsync(clip.Id, [Platform.Instagram], null, CancellationToken.None);

        await CreatePublisher().PublishAsync(clip.Id, [Platform.Instagram], null, CancellationToken.None);

        AssertPosted(_instagram, Times.Exactly(2));
    }

    // Marked published, the content was refused by every later attempt, so the primary could never go out.
    [Theory]
    [InlineData(ContentStatus.Scheduled)]
    [InlineData(ContentStatus.Approved)]
    public async Task Article_PostedToAnotherPlatformOnly_CanStillGoToItsPrimary(ContentStatus status)
    {
        var article = await SaveAsync(ContentType.Blog, status, [Platform.YouTube, Platform.Instagram]);

        await CreatePublisher().PublishAsync(article.Id, [Platform.Instagram], null, CancellationToken.None);
        Assert.Equal(status, article.Status);

        var result = await CreatePublisher().PublishAsync(article.Id, null, null, CancellationToken.None);

        Assert.True(result.PrimarySuccess);
        Assert.Equal(ContentStatus.Published, article.Status);
        AssertPosted(_youTube, Times.Once());
        AssertPosted(_instagram, Times.Once());
    }

    // The primary is not coming, so waiting for it would leave the content scheduled for good.
    [Fact]
    public async Task ContentWhoseOwnTargetsLeaveOutThePrimary_IsDoneWithoutIt()
    {
        var article = await SaveAsync(ContentType.Blog, ContentStatus.Scheduled, [Platform.Instagram]);

        await CreatePublisher().PublishAsync(article.Id);

        Assert.Equal(ContentStatus.Published, article.Status);
        AssertPosted(_youTube, Times.Never());
    }

    // The planned platform still has a job booked, and marking the content published would cancel it.
    [Fact]
    public async Task ContentWhoseOwnTargetsLeaveOutThePrimary_StillWaitsForThoseTargets()
    {
        var article = await SaveAsync(ContentType.Blog, ContentStatus.Scheduled, [Platform.LinkedIn]);

        await CreatePublisher().PublishAsync(article.Id, [Platform.Instagram], null, CancellationToken.None);

        Assert.Equal(ContentStatus.Scheduled, article.Status);
    }

    // Rescheduling can swap a held clip's targets, leaving a platform that is not its primary as the only one.
    [Theory]
    [InlineData(true, ContentStatus.Published, 0)]
    [InlineData(false, ContentStatus.Scheduled, 1)]
    public async Task HeldClipWhoseOwnTargetsLeaveOutThePrimary_KeepsItsVideoUntilOneIsOut(
        bool posts, ContentStatus status, int videosHeld)
    {
        var clip = await SaveHeldClipAsync();
        clip.TargetPlatforms = [Platform.Instagram];
        await _db.SaveChangesAsync();
        Answers(_instagram, posts);

        await CreatePublisher().PublishAsync(clip.Id);

        Assert.Equal(status, clip.Status);
        Assert.Equal(videosHeld, _db.HeldMedia.Count());
    }

    private ContentPublisher CreatePublisher()
    {
        var services = new ServiceCollection();
        services.AddKeyedSingleton(Platform.YouTube, _youTube.Object);
        services.AddKeyedSingleton(Platform.Instagram, _instagram.Object);
        return new ContentPublisher(_db, services.BuildServiceProvider(), _transformer.Object, _mediaHost.Object,
            _capabilities.Object, NullLogger<ContentPublisher>.Instance);
    }

    private async Task<Content> SaveHeldClipAsync(ContentType type = ContentType.SocialClip)
    {
        var clip = await SaveAsync(type, ContentStatus.Scheduled, [Platform.YouTube, Platform.Instagram]);
        _db.HeldMedia.Add(new HeldMedia
        {
            ContentId = clip.Id, FileName = "clip.mp4", ContentType = "video/mp4", Data = [1, 2, 3]
        });
        await _db.SaveChangesAsync();
        return clip;
    }

    private async Task<Content> SaveAsync(ContentType type, ContentStatus status, List<Platform> targets)
    {
        var content = new Content
        {
            Title = "Test", Body = "Body", ContentType = type, Status = status,
            PrimaryPlatform = Platform.YouTube, TargetPlatforms = targets,
            ScheduledAt = status == ContentStatus.Scheduled ? DateTimeOffset.UtcNow.AddHours(2) : null
        };
        _db.Contents.Add(content);
        await _db.SaveChangesAsync();
        return content;
    }

    private static void Answers(Mock<IPlatformConnector> connector, bool success) =>
        connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(success
                ? new PlatformPublishResult(true, "https://example.com/post", "post-1", null)
                : new PlatformPublishResult(false, null, null, "Timed out"));

    private static void AssertPosted(Mock<IPlatformConnector> connector, Times times) =>
        connector.Verify(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()), times);
}
