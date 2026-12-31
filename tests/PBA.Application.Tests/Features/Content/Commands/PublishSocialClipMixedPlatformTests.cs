using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Application.Features.Content.Commands;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Publishing;
using Xunit;
using ContentEntity = PBA.Domain.Entities.Content;

namespace PBA.Application.Tests.Features.Content.Commands;

/// <summary>
/// One clip, several platforms, one slot. The platforms disagree about who does the waiting, so the
/// real planner, capability reader and publisher run here and only the platforms themselves are fake.
/// </summary>
public sealed class PublishSocialClipMixedPlatformTests : IDisposable
{
    private static readonly DateTimeOffset Slot = DateTimeOffset.UtcNow.AddDays(5);
    private static readonly DateTimeOffset YouTubeHandover = DateTimeOffset.UtcNow.AddDays(3);

    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    private readonly Dictionary<Platform, Mock<IPlatformConnector>> _connectors = [];
    private readonly List<(Platform Platform, DateTimeOffset? ReleaseAt)> _sent = [];
    private readonly List<(Guid ContentId, DateTimeOffset At)> _jobs = [];
    private readonly Mock<IUploadPacer> _pacer = new();
    private readonly ServiceProvider _services;
    private readonly PlatformCapabilityReader _capabilities;

    public PublishSocialClipMixedPlatformTests()
    {
        _pacer.Setup(p => p.NextHandoverSlotAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(YouTubeHandover);

        var services = new ServiceCollection();
        services.AddKeyedSingleton(Platform.YouTube, _pacer.Object);
        AddConnector(services, Platform.YouTube, schedules: true, paced: true);
        AddConnector(services, Platform.TikTok, schedules: true, fetchesLater: true, horizon: TimeSpan.FromDays(7));
        AddConnector(services, Platform.Instagram, schedules: false);
        AddConnector(services, Platform.LinkedIn, schedules: false);

        _services = services.BuildServiceProvider();
        _capabilities = new PlatformCapabilityReader(_services);
    }

    public void Dispose()
    {
        _services.Dispose();
        _db.Dispose();
    }

    // YouTube is handed the clip days early and keeps it private until Friday. Instagram has no such
    // thing: whatever reaches it is public. Sending both in one call put Instagram up on Wednesday.
    [Fact]
    public async Task AnEarlyYouTubeHandover_DoesNotTakeInstagramPublicWithIt()
    {
        await SendAsync(Platform.YouTube, Platform.Instagram);
        await RunJobsAsync(before: Slot);

        Assert.Equal([(Platform.YouTube, Slot)], _sent);
    }

    // The same fault without any wait: Buffer takes a near slot during the request itself.
    [Fact]
    public async Task AClipBufferTakesAtOnce_DoesNotTakeInstagramPublicWithIt()
    {
        await SendAsync(Platform.TikTok, Platform.Instagram);

        Assert.Equal([(Platform.TikTok, Slot)], _sent);
    }

    // Whichever is named first, each platform gets the clip once. Those that can wait are told the slot,
    // and those that cannot see nothing until it arrives.
    [Theory]
    [InlineData(Platform.YouTube, Platform.TikTok, Platform.Instagram, Platform.LinkedIn)]
    [InlineData(Platform.TikTok, Platform.LinkedIn, Platform.YouTube, Platform.Instagram)]
    [InlineData(Platform.Instagram, Platform.YouTube, Platform.LinkedIn, Platform.TikTok)]
    [InlineData(Platform.LinkedIn, Platform.Instagram, Platform.TikTok, Platform.YouTube)]
    public async Task AnyOrderOfPlatforms_EachGoesOutOnceAtItsOwnTime(params Platform[] platforms)
    {
        var result = await SendAsync(platforms);
        Assert.True(result.IsSuccess);

        await RunJobsAsync(before: Slot);
        Assert.Equal(
            new[] { (Platform.TikTok, (DateTimeOffset?)Slot), (Platform.YouTube, Slot) }.ToHashSet(),
            _sent.ToHashSet());

        await RunJobsAsync(before: DateTimeOffset.MaxValue);
        Assert.Equal(platforms.Order(), _sent.Select(s => s.Platform).Order());
        Assert.Empty(_db.HeldMedia);
    }

    // YouTube's pacer and the failed-at-its-slot check both read the record's primary platform, so a
    // platform that is only a secondary is invisible to them.
    [Fact]
    public async Task EachPlatform_HasItsOwnRecordHandoverAndVideo()
    {
        await SendAsync(Platform.Instagram, Platform.YouTube);

        var records = await _db.Contents.ToDictionaryAsync(c => c.PrimaryPlatform);
        Assert.Equal(Slot, records[Platform.Instagram].HandoverAt);
        Assert.Equal(YouTubeHandover, records[Platform.YouTube].HandoverAt);
        Assert.All(records.Values, c => Assert.Equal([c.PrimaryPlatform], c.TargetPlatforms));
        Assert.All(records.Values, c => Assert.Equal(ContentStatus.Scheduled, c.Status));
        Assert.Equal(records.Values.Select(c => c.Id).Order(), _db.HeldMedia.Select(h => h.ContentId).ToList().Order());
    }

    [Fact]
    public async Task APlatformNamedTwice_IsPostedOnce()
    {
        await SendAsync(Platform.TikTok, Platform.TikTok);

        Assert.Single(_sent);
        Assert.Single(_db.Contents);
    }

    // The caller re-sends the whole request after a refusal, so nothing may have gone out by then.
    [Fact]
    public async Task WhenAnyPlatformCannotBePlanned_NothingIsSentOrBooked()
    {
        _pacer.Setup(p => p.NextHandoverSlotAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTimeOffset?)null);

        var result = await SendAsync(Platform.TikTok, Platform.Instagram, Platform.YouTube);

        Assert.False(result.IsSuccess);
        Assert.Contains("YouTube", string.Join(" ", result.Errors));
        AssertNothingBooked();
        Assert.Empty(_db.Contents);
        Assert.Empty(_sent);
    }

    // The same rule when the first platform turns the clip down.
    [Fact]
    public async Task WhenTheFirstPlatformFails_TheOthersAreNotBooked()
    {
        ConnectorAnswers(Platform.TikTok, new PlatformPublishResult(false, null, null, "Buffer said no"));

        var result = await SendAsync(Platform.TikTok, Platform.Instagram);

        Assert.False(result.IsSuccess);
        Assert.Contains("Buffer said no", string.Join(" ", result.Errors));
        AssertNothingBooked();
    }

    // Once one platform has the clip, reporting the request as failed would get it sent there again.
    [Fact]
    public async Task WhenALaterPlatformFails_TheRequestSucceedsAndNamesIt()
    {
        ConnectorAnswers(Platform.TikTok, new PlatformPublishResult(false, null, null, "Buffer said no"));

        var result = await SendAsync(Platform.Instagram, Platform.TikTok, Platform.LinkedIn);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [
                new PlatformPublishOutcome(Platform.TikTok, false, null, "Publish to TikTok failed: Buffer said no"),
                new PlatformPublishOutcome(Platform.LinkedIn, true, null, null)
            ],
            result.Value!.SecondaryOutcomes);
        Assert.Equal(2, _jobs.Count);
    }

    [Fact]
    public async Task WhenALaterPlatformThrows_TheRequestSucceedsAndNamesIt()
    {
        _connectors[Platform.TikTok]
            .Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("Buffer timed out"));

        var result = await SendAsync(Platform.Instagram, Platform.TikTok);

        Assert.True(result.IsSuccess);
        var outcome = Assert.Single(result.Value!.SecondaryOutcomes);
        Assert.Equal((false, "Buffer timed out"), (outcome.Success, outcome.Error));
    }

    // With no slot there is nothing to disagree about, and one record lets the publisher pass the first
    // platform's link on to the others.
    [Fact]
    public async Task WithNoSlot_AllPlatformsShareOneRecordAndGoOutNow()
    {
        await SendAsync(slot: null, Platform.TikTok, Platform.Instagram);

        Assert.Equal([Platform.TikTok, Platform.Instagram], _sent.Select(s => s.Platform));
        Assert.Single(_db.Contents);
        Assert.Empty(_jobs);
    }

    private void AssertNothingBooked()
    {
        Assert.Empty(_jobs);
        Assert.Empty(_db.HeldMedia);
        Assert.DoesNotContain(_db.Contents, c => c.Status == ContentStatus.Scheduled);
    }

    private Task<Result<PublishResult>> SendAsync(params Platform[] platforms) => SendAsync(Slot, platforms);

    private Task<Result<PublishResult>> SendAsync(DateTimeOffset? slot, params Platform[] platforms)
    {
        var scheduler = new Mock<IContentScheduler>();
        scheduler.Setup(s => s.SchedulePublish(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()))
            .Callback((Guid id, DateTimeOffset at) => _jobs.Add((id, at)))
            .Returns("job");

        var planner = new HandoverPlanner(_capabilities, _services, TimeProvider.System);
        var handler = new PublishSocialClip.Handler(_db, CreatePublisher(), planner, scheduler.Object);

        return handler.Handle(
            new PublishSocialClip.Command("Clip", "caption",
                new MediaAttachment([1, 2, 3], "clip.mp4", "video/mp4"), platforms, slot),
            CancellationToken.None);
    }

    /// <summary>Fires the booked hand-overs that fall due before a moment, as Hangfire would.</summary>
    private async Task RunJobsAsync(DateTimeOffset before)
    {
        var due = _jobs.Where(j => j.At < before).ToList();
        _jobs.RemoveAll(due.Contains);
        foreach (var job in due)
            await CreatePublisher().PublishAsync(job.ContentId);
    }

    private ContentPublisher CreatePublisher()
    {
        var transformer = new Mock<IContentTransformer>();
        transformer.Setup(t => t.TransformAsync(
                It.IsAny<ContentEntity>(), It.IsAny<Platform>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("caption");

        var mediaHost = new Mock<IMediaHost>();
        mediaHost.Setup(m => m.UploadAsync(
                It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HostedMedia("https://media.example/clip.mp4", "clip.mp4"));

        return new ContentPublisher(_db, _services, transformer.Object, mediaHost.Object, _capabilities,
            NullLogger<ContentPublisher>.Instance);
    }

    private void AddConnector(IServiceCollection services, Platform platform, bool schedules,
        bool paced = false, bool fetchesLater = false, TimeSpan? horizon = null)
    {
        var connector = _connectors[platform] = new Mock<IPlatformConnector>();
        connector.Setup(c => c.GetCapabilities()).Returns(new PlatformCapabilities(
            MaxCharacters: 2200,
            SupportsMarkdown: false,
            SupportsHtml: false,
            SupportsImages: false,
            SupportsScheduling: schedules,
            SupportsThreads: false,
            SupportedMediaTypes: ["video/mp4"],
            RequiresPacedHandover: paced,
            FetchesHostedMediaAtPostTime: fetchesLater,
            SchedulingHorizon: horizon));
        ConnectorAnswers(platform, new PlatformPublishResult(true, null, "post-1", null));
        services.AddKeyedSingleton(platform, connector.Object);
    }

    private void ConnectorAnswers(Platform platform, PlatformPublishResult result) =>
        _connectors[platform]
            .Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Callback((PlatformPublishRequest r, CancellationToken _) => _sent.Add((platform, r.ScheduledAt)))
            .ReturnsAsync(result);
}
