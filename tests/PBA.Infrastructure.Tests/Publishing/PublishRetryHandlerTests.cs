using Hangfire;
using Hangfire.Common;
using Hangfire.States;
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

public class PublishRetryHandlerTests : IDisposable
{
    private readonly DbContextOptions<ApplicationDbContext> _dbOptions;
    private readonly IServiceProvider _serviceProvider;
    private readonly ApplicationDbContext _dbContext;
    private readonly Mock<IContentTransformer> _transformer = new();
    private readonly Mock<IBackgroundJobClient> _jobClient = new();
    private readonly Mock<IPlatformConnector> _connector = new();
    private readonly Mock<IPlatformCapabilityReader> _capabilities = new();
    private readonly Mock<IContentPublisher> _publisher = new();
    private readonly PublishRetryHandler _handler;

    public PublishRetryHandlerTests()
    {
        _dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ApplicationDbContext(_dbOptions);

        var services = new ServiceCollection();
        services.AddKeyedSingleton<IPlatformConnector>(Platform.Medium, _connector.Object);
        services.AddKeyedSingleton<IPlatformConnector>(Platform.LinkedIn, _connector.Object);
        _serviceProvider = services.BuildServiceProvider();

        _transformer.Setup(t => t.TransformAsync(It.IsAny<Content>(), It.IsAny<Platform>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("transformed-content");

        _handler = CreateHandler(_dbContext);
    }

    private PublishRetryHandler CreateHandler(ApplicationDbContext db, IContentPublisher? publisher = null) => new(
        db, _serviceProvider, _transformer.Object, _jobClient.Object,
        _capabilities.Object, publisher ?? _publisher.Object, NullLogger<PublishRetryHandler>.Instance);

    private ContentPublisher CreateRealPublisher(ApplicationDbContext db)
    {
        var host = new Mock<IMediaHost>();
        host.Setup(h => h.UploadAsync(It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HostedMedia("https://media.example.com/clip.mp4", "clip.mp4"));
        return new ContentPublisher(db, _serviceProvider, _transformer.Object, host.Object,
            _capabilities.Object, NullLogger<ContentPublisher>.Instance);
    }

    private (Content Content, ContentPlatformPublish Record) SeedFailedRecord(
        int retryCount = 0, Platform platform = Platform.Medium)
    {
        var content = new Content
        {
            Title = "Test Post",
            Body = "Test body",
            PrimaryPlatform = Platform.Blog,
            Status = ContentStatus.Published,
            Tags = ["AI"]
        };
        _dbContext.Contents.Add(content);

        var record = new ContentPlatformPublish
        {
            ContentId = content.Id,
            Platform = platform,
            Status = PublishStatus.Failed,
            RetryCount = retryCount,
            ErrorMessage = "Previous failure"
        };
        _dbContext.ContentPlatformPublishes.Add(record);
        _dbContext.SaveChanges();

        return (content, record);
    }

    [Fact]
    public async Task RetryAsync_PublishedRecord_SkipsWithoutPublishing()
    {
        var content = new Content { Title = "Test", PrimaryPlatform = Platform.Blog };
        _dbContext.Contents.Add(content);
        var record = new ContentPlatformPublish
        {
            ContentId = content.Id,
            Platform = Platform.Medium,
            Status = PublishStatus.Published,
            PublishedUrl = "https://example.com/post"
        };
        _dbContext.ContentPlatformPublishes.Add(record);
        await _dbContext.SaveChangesAsync();

        var result = await _handler.RetryAsync(record.Id);

        Assert.Equal(RetryOutcome.AlreadyPublished, result.Outcome);
        Assert.Equal("https://example.com/post", result.PublishedUrl);

        _connector.Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RetryAsync_Success_UpdatesRecordToPublished()
    {
        var (_, record) = SeedFailedRecord();
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformPublishResult(true, "https://medium.com/p/123", "post-123", null));

        var result = await _handler.RetryAsync(record.Id);

        Assert.Equal(new PublishRetryResult(RetryOutcome.Published, PublishedUrl: "https://medium.com/p/123"), result);

        var updated = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(PublishStatus.Published, updated!.Status);
        Assert.Equal("https://medium.com/p/123", updated.PublishedUrl);
        Assert.Equal("post-123", updated.PlatformPostId);
        Assert.NotNull(updated.PublishedAt);
        Assert.Null(updated.NextRetryAt);
    }

    [Fact]
    public async Task RetryAsync_Failure_IncrementsRetryCount()
    {
        var (_, record) = SeedFailedRecord(retryCount: 0);
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformPublishResult(false, null, null, "API error"));

        var result = await _handler.RetryAsync(record.Id);

        Assert.Equal(new PublishRetryResult(RetryOutcome.Failed, "API error"), result);

        var updated = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(1, updated!.RetryCount);
        Assert.Equal(PublishStatus.Failed, updated.Status);
        Assert.Equal("API error", updated.ErrorMessage);
    }

    [Fact]
    public async Task RetryAsync_UnderMaxRetries_SchedulesNextRetry()
    {
        var (_, record) = SeedFailedRecord(retryCount: 0);
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformPublishResult(false, null, null, "API error"));

        await _handler.RetryAsync(record.Id);

        var updated = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.NotNull(updated!.NextRetryAt);

        _jobClient.Verify(c => c.Create(
            It.IsAny<Job>(),
            It.IsAny<IState>()), Times.Once);
    }

    [Fact]
    public async Task RetryAsync_AtMaxRetries_MarksAsPermanentlyFailed()
    {
        var (_, record) = SeedFailedRecord(retryCount: 2);
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformPublishResult(false, null, null, "Still failing"));

        await _handler.RetryAsync(record.Id);

        var updated = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(3, updated!.RetryCount);
        Assert.Equal(PublishStatus.Failed, updated.Status);
        Assert.Null(updated.NextRetryAt);

        _jobClient.Verify(c => c.Create(
            It.IsAny<Job>(),
            It.IsAny<IState>()), Times.Never);
    }

    [Fact]
    public async Task RetryAsync_BackoffIncreases_30min_2hours()
    {
        var (content, record) = SeedFailedRecord(retryCount: 0);
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformPublishResult(false, null, null, "API error"));

        await _handler.RetryAsync(record.Id);

        var afterFirst = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(1, afterFirst!.RetryCount);
        var firstRetryAt = afterFirst.NextRetryAt!.Value;
        var expectedFirst = TimeSpan.FromMinutes(30);
        var actualFirst = firstRetryAt - DateTimeOffset.UtcNow;
        Assert.InRange(actualFirst.TotalMinutes, expectedFirst.TotalMinutes - 1, expectedFirst.TotalMinutes + 1);

        await _handler.RetryAsync(record.Id);

        var afterSecond = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(2, afterSecond!.RetryCount);
        var secondRetryAt = afterSecond.NextRetryAt!.Value;
        var expectedSecond = TimeSpan.FromHours(2);
        var actualSecond = secondRetryAt - DateTimeOffset.UtcNow;
        Assert.InRange(actualSecond.TotalMinutes, expectedSecond.TotalMinutes - 1, expectedSecond.TotalMinutes + 1);
    }

    [Fact]
    public async Task RetryAsync_ConnectorThrows_IncrementsRetryAndStoresMessage()
    {
        var (_, record) = SeedFailedRecord(retryCount: 0);
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Connection refused"));

        await _handler.RetryAsync(record.Id);

        var updated = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(1, updated!.RetryCount);
        Assert.Equal("Connection refused", updated.ErrorMessage);
        Assert.NotNull(updated.NextRetryAt);
    }

    [Fact]
    public async Task RetryAsync_NonexistentRecord_ReturnsWithoutError()
    {
        await _handler.RetryAsync(Guid.NewGuid());

        _connector.Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // --- Clips PBA is still holding ---

    private ContentPlatformPublish SeedHeldClip(DateTimeOffset scheduledAt, DateTimeOffset? handoverAt = null)
    {
        var (content, record) = SeedFailedRecord();
        content.ContentType = ContentType.SocialClip;
        content.PrimaryPlatform = Platform.Medium;
        content.Status = ContentStatus.Scheduled;
        content.ScheduledAt = scheduledAt;
        content.HandoverAt = handoverAt;
        content.CoverFrameOffsetMs = 960;
        _dbContext.HeldMedia.Add(new HeldMedia
        {
            ContentId = content.Id, FileName = "clip.mp4", ContentType = "video/mp4", Data = [1, 2, 3]
        });
        _dbContext.SaveChanges();
        return record;
    }

    private PlatformPublishRequest? _sent;

    private void CaptureRequest(bool success = true) =>
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PlatformPublishRequest, CancellationToken>((r, _) => _sent = r)
            .ReturnsAsync(new PlatformPublishResult(success, null, null, success ? null : "API error"));

    [Fact]
    public async Task RetryAsync_HeldClip_ResendsItsVideo()
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddHours(-1));
        CaptureRequest();

        await _handler.RetryAsync(record.Id);

        Assert.Equal([1, 2, 3], _sent!.Media!.Data);
        Assert.Equal("clip.mp4", _sent.Media.FileName);
        Assert.True(_sent.Media.IsVideo);
        Assert.Equal(960, _sent.CoverFrameOffsetMs);
    }

    // YouTube and TikTok take a clip before its slot and release it themselves. A retry in that window
    // without the slot would put it in public early. Once the slot has passed the only useful meaning of
    // a retry is "post it now".
    [Theory]
    [InlineData(true, 24, true)]
    [InlineData(true, -1, false)]
    [InlineData(false, -1, false)]
    public async Task RetryAsync_HeldClip_KeepsAFutureSlotOnlyWherePlatformWaits(
        bool platformSchedules, int slotInHours, bool expectSlot)
    {
        var slot = DateTimeOffset.UtcNow.AddHours(slotInHours);
        var record = SeedHeldClip(slot, handoverAt: DateTimeOffset.UtcNow.AddHours(-2));
        _capabilities.Setup(c => c.SupportsScheduling(Platform.Medium)).Returns(platformSchedules);
        CaptureRequest();

        await _handler.RetryAsync(record.Id);

        Assert.Equal(expectSlot ? slot : null, _sent!.ScheduledAt);
    }

    // A clip that failed and was rescheduled keeps its old failed record, and PBA will send it at the new
    // slot. Sending it now as well would make it public early where the platform cannot hold it, and
    // could put it up twice where the platform can.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryAsync_RescheduledClip_LeavesItToItsSlot(bool platformSchedules)
    {
        _capabilities.Setup(c => c.SupportsScheduling(Platform.Medium)).Returns(platformSchedules);
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddDays(7));
        CaptureRequest();

        var result = await _handler.RetryAsync(record.Id);

        Assert.Equal(RetryOutcome.StillScheduled, result.Outcome);
        Assert.True(result.WaitingUntil > DateTimeOffset.UtcNow);

        Assert.Null(_sent);
        var updated = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(PublishStatus.Failed, updated!.Status);
        Assert.Contains("scheduled", updated.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        _publisher.Verify(p => p.PublishAsync(It.IsAny<Guid>()), Times.Never);
    }

    // Uploading a clip outlasts the web proxy's timeout, which cancels the caller's token. Losing the
    // outcome of a post that went out would leave it marked failed, ready to be posted again.
    [Fact]
    public async Task RetryAsync_CallerGivesUpWhilePosting_StillRecordsThePost()
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddHours(-1));
        using var caller = new CancellationTokenSource();
        var postingToken = new CancellationToken(canceled: true);
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PlatformPublishRequest, CancellationToken>((_, ct) =>
            {
                postingToken = ct;
                caller.Cancel();
            })
            .ReturnsAsync(new PlatformPublishResult(true, "https://example.com/post", "post-1", null));

        await _handler.RetryAsync(record.Id, caller.Token);

        Assert.False(postingToken.IsCancellationRequested);
        await using var fresh = new ApplicationDbContext(_dbOptions);
        var saved = await fresh.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(PublishStatus.Published, saved!.Status);
    }

    // The record stays Failed for the minutes an upload takes, so a second click would post again.
    [Fact]
    public async Task RetryAsync_SecondRetryWhileFirstIsPosting_PostsOnce()
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddHours(-1));
        var outcome = new TaskCompletionSource<PlatformPublishResult>();
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Returns(outcome.Task);
        await using var otherDb = new ApplicationDbContext(_dbOptions);

        var first = _handler.RetryAsync(record.Id);
        var second = CreateHandler(otherDb).RetryAsync(record.Id);
        var postingDuring = new PublishActivity().Posting();
        outcome.SetResult(new PlatformPublishResult(true, "https://example.com/post", "post-1", null));
        await Task.WhenAll(first, second);

        Assert.Contains((record.ContentId, record.Platform), postingDuring);
        Assert.DoesNotContain((record.ContentId, record.Platform), new PublishActivity().Posting());
        Assert.Equal(RetryOutcome.Published, (await first).Outcome);
        Assert.Equal(RetryOutcome.AlreadyPosting, (await second).Outcome);

        _connector.Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // The scheduled post and a retry of the same clip's older failure can meet at the slot.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetryAsync_MeetsTheScheduledPost_PostsOnce(bool retryStartsFirst)
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddMinutes(-1));
        var outcome = new TaskCompletionSource<PlatformPublishResult>();
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Returns(outcome.Task);
        await using var otherDb = new ApplicationDbContext(_dbOptions);
        Func<Task> retry = () => _handler.RetryAsync(record.Id);
        Func<Task> scheduled = () => CreateRealPublisher(otherDb).PublishAsync(record.ContentId);

        var first = retryStartsFirst ? retry() : scheduled();
        var second = retryStartsFirst ? scheduled() : retry();
        outcome.SetResult(new PlatformPublishResult(true, "https://example.com/post", "post-1", null));
        await Task.WhenAll(first, second);

        _connector.Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // The retry takes the place of the scheduled post, so its failure counts as the failure at this slot.
    // Otherwise the next restart would see only the failure from before the reschedule and post again.
    [Fact]
    public async Task RetryAsync_FailsAfterTheSlot_IsNotRepeatedByTheNextRestart()
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddMinutes(-1));
        record.PublishedAt = DateTimeOffset.UtcNow.AddDays(-1);
        await _dbContext.SaveChangesAsync();
        CaptureRequest(success: false);

        await _handler.RetryAsync(record.Id);
        await using var otherDb = new ApplicationDbContext(_dbOptions);
        await CreateRealPublisher(otherDb).PublishAsync(record.ContentId);

        _connector.Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // With the real publisher: the retry must let go of the clip before asking the publisher to finish.
    [Fact]
    public async Task RetryAsync_HeldClipSucceeds_ContentEndsPublishedAndVideoReleased()
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddHours(-1));
        CaptureRequest();

        await CreateHandler(_dbContext, CreateRealPublisher(_dbContext)).RetryAsync(record.Id);

        await using var fresh = new ApplicationDbContext(_dbOptions);
        Assert.Equal(ContentStatus.Published, (await fresh.Contents.FindAsync(record.ContentId))!.Status);
        Assert.Empty(fresh.HeldMedia);
        _connector.Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // Two platforms of one post can fail together, and each keeps its own retry.
    [Fact]
    public async Task RetryAsync_TwoPlatformsOfOnePostAtOnce_BothArePosted()
    {
        var (content, medium) = SeedFailedRecord();
        var linkedIn = new ContentPlatformPublish
        {
            ContentId = content.Id, Platform = Platform.LinkedIn, Status = PublishStatus.Failed
        };
        _dbContext.ContentPlatformPublishes.Add(linkedIn);
        await _dbContext.SaveChangesAsync();
        var outcome = new TaskCompletionSource<PlatformPublishResult>();
        _connector.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Returns(outcome.Task);
        await using var otherDb = new ApplicationDbContext(_dbOptions);

        var first = _handler.RetryAsync(medium.Id);
        var second = CreateHandler(otherDb).RetryAsync(linkedIn.Id);
        outcome.SetResult(new PlatformPublishResult(true, "https://example.com/post", "post-1", null));
        await Task.WhenAll(first, second);

        _connector.Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    // A retry that finished must not block the next one: a clip that failed twice can be tried again.
    [Fact]
    public async Task RetryAsync_AfterAFailedRetry_CanBeTriedAgain()
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddHours(-1));
        CaptureRequest(success: false);

        await _handler.RetryAsync(record.Id);
        await _handler.RetryAsync(record.Id);

        _connector.Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    // A failure can be an attempt that landed but answered late. Repeating a clip by itself could post
    // it twice, so only a person who has looked at the account may try again.
    [Fact]
    public async Task RetryAsync_ClipFails_DoesNotScheduleAnotherAttempt()
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddHours(-1));
        CaptureRequest(success: false);

        await _handler.RetryAsync(record.Id);

        var updated = await _dbContext.ContentPlatformPublishes.FindAsync(record.Id);
        Assert.Equal(PublishStatus.Failed, updated!.Status);
        Assert.Equal(1, updated.RetryCount);
        Assert.Null(updated.NextRetryAt);
        _jobClient.Verify(c => c.Create(It.IsAny<Job>(), It.IsAny<IState>()), Times.Never);
        _publisher.Verify(p => p.PublishAsync(It.IsAny<Guid>()), Times.Never);
    }

    // The publisher sees the primary is already out, marks the content published and drops the video.
    // It decides that from the saved record, so calling it before the save would post the clip again.
    [Fact]
    public async Task RetryAsync_HeldClipSucceeds_LetsPublisherFinishTheContent()
    {
        var record = SeedHeldClip(DateTimeOffset.UtcNow.AddHours(-1));
        CaptureRequest();
        PublishStatus? savedWhenCalled = null;
        _publisher.Setup(p => p.PublishAsync(record.ContentId)).Returns(async () =>
        {
            await using var fresh = new ApplicationDbContext(_dbOptions);
            savedWhenCalled = (await fresh.ContentPlatformPublishes.FindAsync(record.Id))!.Status;
        });

        await _handler.RetryAsync(record.Id);

        _publisher.Verify(p => p.PublishAsync(record.ContentId), Times.Once);
        Assert.Equal(PublishStatus.Published, savedWhenCalled);
    }

    // A post that failed at its slot and went out on a later sweep keeps its old failed record.
    [Fact]
    public async Task RetryAsync_AlreadyPublishedUnderAnotherRecord_DoesNotPostAgain()
    {
        var (content, record) = SeedFailedRecord();
        _dbContext.ContentPlatformPublishes.Add(new ContentPlatformPublish
        {
            ContentId = content.Id, Platform = Platform.Medium, Status = PublishStatus.Published
        });
        await _dbContext.SaveChangesAsync();
        CaptureRequest();

        var result = await _handler.RetryAsync(record.Id);

        Assert.Equal(RetryOutcome.AlreadyPublished, result.Outcome);

        Assert.Null(_sent);
    }

    // Unpublishing or restoring a post sends it back to Draft. Neither the button nor an automatic retry
    // that was already queued may put that draft up.
    [Theory]
    [InlineData(ContentStatus.Idea)]
    [InlineData(ContentStatus.Draft)]
    [InlineData(ContentStatus.Review)]
    [InlineData(ContentStatus.Archived)]
    public async Task RetryAsync_PostThatIsNotApproved_SendsNothing(ContentStatus status)
    {
        var (content, record) = SeedFailedRecord();
        content.Status = status;
        await _dbContext.SaveChangesAsync();
        CaptureRequest();

        var result = await _handler.RetryAsync(record.Id);

        Assert.Null(_sent);
        Assert.Equal(RetryOutcome.Failed, result.Outcome);
        Assert.Contains("nothing was sent", result.Message);
        Assert.Equal(PublishStatus.Failed, record.Status);
    }

    public void Dispose() => _dbContext.Dispose();
}
