using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Application.Features.Content.Queries;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Publishing;
using Xunit;
using ContentEntity = PBA.Domain.Entities.Content;

namespace PBA.Application.Tests.Features.Content;

/// <summary>
/// A person can post scheduled content to a platform ahead of its slot, and that can fail. These run the
/// real publisher, the real retry and the real list together, because the fault was that they disagreed
/// about what PBA would still send.
/// </summary>
public sealed class EarlyPostFailureTests : IDisposable
{
    private static readonly byte[] Video = [1, 2, 3];

    private readonly DbContextOptions<ApplicationDbContext> _options =
        new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly Dictionary<Platform, Mock<IPlatformConnector>> _connectors = new()
    {
        [Platform.YouTube] = new(),
        [Platform.Instagram] = new(),
        [Platform.LinkedIn] = new()
    };
    private readonly Mock<IBackgroundJobClient> _jobs = new();
    private readonly ServiceProvider _services;

    public EarlyPostFailureTests()
    {
        var services = new ServiceCollection();
        foreach (var (platform, connector) in _connectors)
        {
            services.AddKeyedSingleton(platform, connector.Object);
            Answers(platform, success: true);
        }
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    // The list may leave a failure out, and Retry may decline to send, only when PBA's own job will send
    // that platform at the slot. Any other answer leaves a post that nobody sends and nobody hears about.
    [Theory]
    [InlineData(ContentType.SocialClip, "YouTube,Instagram", Platform.YouTube, true)]
    [InlineData(ContentType.SocialClip, "YouTube,Instagram", Platform.Instagram, false)]
    [InlineData(ContentType.SocialClip, "YouTube", Platform.Instagram, false)]
    [InlineData(ContentType.SocialClip, "", Platform.YouTube, true)]
    [InlineData(ContentType.SocialClip, "", Platform.Instagram, false)]
    [InlineData(ContentType.SocialClip, "Instagram", Platform.Instagram, false)]
    [InlineData(ContentType.Blog, "YouTube,LinkedIn", Platform.YouTube, true)]
    [InlineData(ContentType.Blog, "YouTube,LinkedIn", Platform.LinkedIn, true)]
    [InlineData(ContentType.Blog, "YouTube", Platform.LinkedIn, false)]
    [InlineData(ContentType.Blog, "LinkedIn", Platform.YouTube, false)]
    public async Task AnEarlyFailure_IsLeftToTheSlot_OnlyWhenTheSlotSendsIt(
        ContentType type, string targets, Platform failed, bool sentAtSlot)
    {
        var id = await SaveAsync(type, targets);
        Answers(failed, success: false);
        await PostEarlyAsync(id, failed);

        var listed = await ListedAsync();
        var retry = await RetryAsync(id, failed);
        _connectors[failed].Invocations.Clear();
        await RunSlotJobAsync(id);

        Sent(failed, times: sentAtSlot ? 1 : 0);
        Assert.Equal(sentAtSlot, retry.Outcome == RetryOutcome.StillScheduled);
        Assert.Equal(sentAtSlot, !listed.Contains(failed));
    }

    [Fact]
    public async Task Retry_SendsTheClipNow_AndLeavesTheRestForTheSlot()
    {
        var id = await SaveClipThatFailedEarlyOnInstagramAsync();
        Answers(Platform.Instagram, success: true);

        var retry = await RetryAsync(id, Platform.Instagram);

        Assert.Equal(RetryOutcome.Published, retry.Outcome);
        _connectors[Platform.Instagram].Verify(c => c.PublishAsync(
            It.Is<PlatformPublishRequest>(r => r.Media!.Data.SequenceEqual(Video)), It.IsAny<CancellationToken>()), Times.Once);
        Sent(Platform.YouTube, times: 0);
        await using (var db = Db())
        {
            Assert.Equal(ContentStatus.Scheduled, (await db.Contents.SingleAsync()).Status);
            Assert.Single(await db.HeldMedia.ToListAsync());
        }
        Assert.Empty(await ListedAsync());

        _connectors[Platform.Instagram].Invocations.Clear();
        await RunSlotJobAsync(id);

        Sent(Platform.YouTube, times: 1);
        Sent(Platform.Instagram, times: 0);
    }

    [Fact]
    public async Task RetryThatFailsAgain_StaysListed_AndIsNotRepeatedUnattended()
    {
        var id = await SaveClipThatFailedEarlyOnInstagramAsync();

        var retry = await RetryAsync(id, Platform.Instagram);

        Assert.Equal(RetryOutcome.Failed, retry.Outcome);
        Assert.Contains(Platform.Instagram, await ListedAsync());
        Assert.Empty(_jobs.Invocations);
    }

    // The slot's job claims every platform at once, so it gives up while the retry holds one of them, and
    // it does not come back.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlotThatArrivesDuringARetry_IsStillSent(bool retryWorks)
    {
        var id = await SaveClipThatFailedEarlyOnInstagramAsync();
        WhileInstagramIsSending(retryWorks, async () =>
        {
            await EditAsync(c => c.HandoverAt = DateTimeOffset.UtcNow);
            await RunSlotJobAsync(id);
            Sent(Platform.YouTube, times: 0);
        });

        await RetryAsync(id, Platform.Instagram);

        Sent(Platform.YouTube, times: 1);
        Sent(Platform.Instagram, times: 1);
    }

    [Fact]
    public async Task ClipUnscheduledDuringARetry_IsNotSentToItsPrimary()
    {
        var id = await SaveClipThatFailedEarlyOnInstagramAsync();
        WhileInstagramIsSending(true, () => EditAsync(c =>
        {
            c.Status = ContentStatus.Approved;
            c.HandoverAt = c.ScheduledAt = null;
        }));

        await RetryAsync(id, Platform.Instagram);

        Sent(Platform.YouTube, times: 0);
    }

    // An article has no rule against repeating a failure, so the retry must not set off a second try at
    // a slot whose job already ran.
    [Fact]
    public async Task RetryAfterTheSlotFailed_DoesNotRunTheSlotAgain()
    {
        var id = await SaveAsync(ContentType.Blog, "YouTube,LinkedIn");
        Answers(Platform.LinkedIn, success: false);
        Answers(Platform.YouTube, success: false);
        await PostEarlyAsync(id, Platform.LinkedIn);
        await EditAsync(c => c.HandoverAt = c.ScheduledAt = DateTimeOffset.UtcNow);
        await RunSlotJobAsync(id);
        Sent(Platform.YouTube, times: 1);

        await RetryAsync(id, Platform.LinkedIn);

        Sent(Platform.YouTube, times: 1);
    }

    // Instagram is outside this article's plan, so the slot's job does not collide with the retry. It runs
    // and fails while the retry is still sending.
    [Fact]
    public async Task SlotThatFailsDuringARetry_IsNotRunAgain()
    {
        var id = await SaveAsync(ContentType.Blog, "YouTube");
        Answers(Platform.Instagram, success: false);
        Answers(Platform.YouTube, success: false);
        await PostEarlyAsync(id, Platform.Instagram);
        WhileInstagramIsSending(true, async () =>
        {
            await EditAsync(c => c.HandoverAt = c.ScheduledAt = DateTimeOffset.UtcNow);
            await RunSlotJobAsync(id);
        });

        await RetryAsync(id, Platform.Instagram);

        Sent(Platform.YouTube, times: 1);
    }

    private async Task<Guid> SaveClipThatFailedEarlyOnInstagramAsync()
    {
        var id = await SaveAsync(ContentType.SocialClip, "YouTube,Instagram");
        Answers(Platform.Instagram, success: false);
        await PostEarlyAsync(id, Platform.Instagram);
        _connectors[Platform.Instagram].Invocations.Clear();
        return id;
    }

    private async Task<Guid> SaveAsync(ContentType type, string targets)
    {
        var slot = DateTimeOffset.UtcNow.AddDays(2);
        var content = new ContentEntity
        {
            Title = "post",
            Body = "x",
            ContentType = type,
            Status = ContentStatus.Scheduled,
            PrimaryPlatform = Platform.YouTube,
            TargetPlatforms = targets.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<Platform>).ToList(),
            ScheduledAt = slot,
            HandoverAt = slot
        };
        await using var db = Db();
        db.Contents.Add(content);
        if (type == ContentType.SocialClip)
            db.HeldMedia.Add(new HeldMedia { ContentId = content.Id, FileName = "c.mp4", ContentType = "video/mp4", Data = Video });
        await db.SaveChangesAsync();
        return content.Id;
    }

    private async Task EditAsync(Action<ContentEntity> edit)
    {
        await using var db = Db();
        edit(await db.Contents.SingleAsync());
        await db.SaveChangesAsync();
    }

    // Each step gets its own context, as each request and job does.
    private async Task PostEarlyAsync(Guid id, Platform platform)
    {
        await using var db = Db();
        await Publisher(db).PublishAsync(id, [platform], null, default);
    }

    private async Task RunSlotJobAsync(Guid id)
    {
        await using var db = Db();
        await Publisher(db).PublishAsync(id);
    }

    private async Task<PublishRetryResult> RetryAsync(Guid id, Platform platform)
    {
        await using var db = Db();
        var record = await db.ContentPlatformPublishes.SingleAsync(p => p.ContentId == id && p.Platform == platform);
        return await new PublishRetryHandler(db, _services, Transformer(), _jobs.Object, Mock.Of<IPlatformCapabilityReader>(),
            Publisher(db), NullLogger<PublishRetryHandler>.Instance).RetryAsync(record.Id);
    }

    private async Task<IReadOnlyList<Platform>> ListedAsync()
    {
        await using var db = Db();
        var listed = await new ListPublishFailures.Handler(db, new PublishActivity())
            .Handle(new ListPublishFailures.Query(), default);
        return listed.Value!.Select(f => f.Publish.Platform).ToList();
    }

    private ApplicationDbContext Db() => new(_options);

    private ContentPublisher Publisher(ApplicationDbContext db)
    {
        var host = new Mock<IMediaHost>();
        host.Setup(h => h.UploadAsync(It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HostedMedia("https://media.example/c.mp4", "c.mp4"));
        return new(db, _services, Transformer(), host.Object, Mock.Of<IPlatformCapabilityReader>(),
            NullLogger<ContentPublisher>.Instance);
    }

    private static IContentTransformer Transformer()
    {
        var transformer = new Mock<IContentTransformer>();
        transformer.Setup(t => t.TransformAsync(It.IsAny<ContentEntity>(), It.IsAny<Platform>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("caption");
        return transformer.Object;
    }

    private void Answers(Platform platform, bool success) =>
        _connectors[platform]
            .Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformPublishResult(success, null, null, success ? null : "failed"));

    private void WhileInstagramIsSending(bool success, Func<Task> meanwhile) =>
        _connectors[Platform.Instagram]
            .Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await meanwhile();
                return new PlatformPublishResult(success, null, null, success ? null : "failed");
            });

    private void Sent(Platform platform, int times) =>
        _connectors[platform].Verify(
            c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(times));
}
