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
    private readonly Mock<IContentScheduler> _scheduler = new();
    private readonly ServiceProvider _services;
    private readonly PlatformCapabilityReader _capabilities;

    public PublishSocialClipMixedPlatformTests()
    {
        _pacer.Setup(p => p.NextHandoverSlotAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(YouTubeHandover);
        _scheduler.Setup(s => s.SchedulePublish(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()))
            .Callback((Guid id, DateTimeOffset at) => _jobs.Add((id, at)))
            .Returns("job");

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

    // The same rule when the one platform that takes the clip at once turns it down.
    [Theory]
    [InlineData(Platform.TikTok, Platform.Instagram)]
    [InlineData(Platform.Instagram, Platform.TikTok)]
    public async Task WhenTheUploadFails_NothingElseIsBooked(params Platform[] platforms)
    {
        ConnectorAnswers(Platform.TikTok, new PlatformPublishResult(false, null, null, "Buffer said no"));

        var result = await SendAsync(platforms);

        Assert.False(result.IsSuccess);
        Assert.Contains("Buffer said no", string.Join(" ", result.Errors));
        AssertNothingBooked();
    }

    // An upload can outlast the proxy in front of PBA. The caller then hears nothing and re-sends, so a
    // booking made before the upload would post twice.
    [Fact]
    public async Task AnUploadDuringTheRequest_HappensBeforeAnythingIsBooked()
    {
        int? bookedAtUpload = null;
        _connectors[Platform.TikTok]
            .Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Callback(() => bookedAtUpload = _jobs.Count)
            .ReturnsAsync(new PlatformPublishResult(true, "https://tiktok.example/1", "post-1", null));

        var result = await SendAsync(Platform.Instagram, Platform.TikTok);

        Assert.Equal(0, bookedAtUpload);
        Assert.Single(_jobs);

        // The answer still speaks for the platforms in the order the caller named them.
        Assert.Null(result.Value!.PrimaryUrl);
        Assert.Equal(
            [new PlatformPublishOutcome(Platform.TikTok, true, "https://tiktok.example/1", null)],
            result.Value.SecondaryOutcomes);
    }

    [Fact]
    public async Task TheAnswer_NamesThePlatformsInTheOrderTheyWereAskedFor()
    {
        var result = await SendAsync(Platform.Instagram, Platform.LinkedIn, Platform.TikTok);

        Assert.True(result.Value!.PrimarySuccess);
        Assert.Equal([Platform.LinkedIn, Platform.TikTok], result.Value.SecondaryOutcomes.Select(o => o.Platform));
        Assert.All(result.Value.SecondaryOutcomes, o => Assert.True(o.Success));
    }

    // Once one platform has the clip, reporting the request as failed would get it sent there again.
    [Fact]
    public async Task WhenASecondUploadFails_TheRequestSucceedsAndNamesIt()
    {
        YouTubeHasRoomNow();
        ConnectorAnswers(Platform.YouTube, new PlatformPublishResult(false, null, null, "Out of quota"));

        var result = await SendAsync(Platform.TikTok, Platform.YouTube, Platform.Instagram);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [
                new PlatformPublishOutcome(Platform.YouTube, false, null, "Publish to YouTube failed: Out of quota"),
                new PlatformPublishOutcome(Platform.Instagram, true, null, null)
            ],
            result.Value!.SecondaryOutcomes);
        Assert.Single(_jobs);
    }

    [Fact]
    public async Task WhenASecondUploadThrows_TheRequestSucceedsAndNamesIt()
    {
        YouTubeHasRoomNow();
        _connectors[Platform.YouTube]
            .Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException("YouTube timed out"));

        var result = await SendAsync(Platform.TikTok, Platform.YouTube);

        Assert.True(result.IsSuccess);
        var outcome = Assert.Single(result.Value!.SecondaryOutcomes);
        Assert.Equal((false, "YouTube timed out"), (outcome.Success, outcome.Error));
    }

    // A platform reported as failed gets the clip sent again, so nothing of the failed booking may stay
    // for the restart sweep to post.
    [Fact]
    public async Task WhenABookingFails_NoTraceOfItIsLeftToPostLater()
    {
        _scheduler.Setup(s => s.SchedulePublish(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()))
            .Throws(new InvalidOperationException("job store is down"));

        var result = await SendAsync(Platform.Instagram, Platform.TikTok);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.PrimarySuccess);
        Assert.Equal(Platform.TikTok, (await _db.Contents.SingleAsync()).PrimaryPlatform);
        AssertNothingBooked();
    }

    // The caller can give up at any point, and will send the clip again if it does. Every booking goes,
    // not just the one in progress.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task WhenTheCallerGivesUpDuringTheBookings_NoTraceOfThemIsLeftToPostLater(int bookingsMade)
    {
        using var caller = new CancellationTokenSource();
        var calls = 0;
        _scheduler.Setup(s => s.SchedulePublish(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()))
            .Callback(() =>
            {
                if (++calls == bookingsMade)
                    caller.Cancel();
            })
            .Returns("job");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => SendAsync(Slot, [Platform.Instagram, Platform.LinkedIn], caller.Token));

        Assert.Empty(_db.Contents);
        AssertNothingBooked();
    }

    // A near slot can pass while an earlier platform is uploading. A late clip posts now, as one that
    // arrives late does.
    [Fact]
    public async Task WhenTheSlotPassesDuringAnUpload_TheHeldPlatformPostsNow()
    {
        var slot = DateTimeOffset.UtcNow.AddSeconds(2);
        _connectors[Platform.TikTok]
            .Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                while (DateTimeOffset.UtcNow <= slot)
                    await Task.Delay(50);
                return new PlatformPublishResult(true, null, "post-1", null);
            });

        await SendAsync(slot, Platform.TikTok, Platform.Instagram);

        Assert.Equal([(Platform.Instagram, null)], _sent);
        Assert.Equal(2, await _db.Contents.CountAsync());
        AssertNothingBooked();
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

    private void YouTubeHasRoomNow() =>
        _pacer.Setup(p => p.NextHandoverSlotAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DateTimeOffset.UtcNow);

    private void AssertNothingBooked()
    {
        Assert.Empty(_jobs);
        Assert.Empty(_db.HeldMedia);
        Assert.DoesNotContain(_db.Contents, c => c.Status == ContentStatus.Scheduled);
    }

    private Task<Result<PublishResult>> SendAsync(params Platform[] platforms) => SendAsync(Slot, platforms);

    private Task<Result<PublishResult>> SendAsync(DateTimeOffset? slot, params Platform[] platforms) =>
        SendAsync(slot, platforms, CancellationToken.None);

    private Task<Result<PublishResult>> SendAsync(DateTimeOffset? slot, Platform[] platforms, CancellationToken ct)
    {
        var planner = new HandoverPlanner(_capabilities, _services, TimeProvider.System);
        var handler = new PublishSocialClip.Handler(_db, CreatePublisher(), planner, _scheduler.Object);

        return handler.Handle(
            new PublishSocialClip.Command("Clip", "caption",
                new MediaAttachment([1, 2, 3], "clip.mp4", "video/mp4"), platforms, slot),
            ct);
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
