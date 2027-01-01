using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Application.Features.Content.Commands;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Publishing;
using Xunit;
using ContentEntity = PBA.Domain.Entities.Content;

namespace PBA.Application.Tests.Features.Content.Commands;

/// <summary>
/// The daily YouTube upload budget, end to end. The real planner, pacer and publisher run here and
/// only YouTube itself is fake, because the fault this guards against sat between them: the pacer
/// counted a mark that an upload made during the request never leaves.
/// </summary>
public sealed class PublishSocialClipDailyBudgetTests : IDisposable
{
    private const int Budget = 4;

    // The handler and the publisher stamp the real time, so the pacer has to run on it as well.
    private static readonly DateTimeOffset Slot = DateTimeOffset.UtcNow.AddDays(5);

    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    private readonly Mock<IPlatformConnector> _youTube = new();
    private readonly List<DateTimeOffset> _booked = [];
    private readonly ServiceProvider _services;
    private int _uploads;

    public PublishSocialClipDailyBudgetTests()
    {
        _youTube.Setup(c => c.GetCapabilities()).Returns(new PlatformCapabilities(
            MaxCharacters: 5000,
            SupportsMarkdown: false,
            SupportsHtml: false,
            SupportsImages: false,
            SupportsScheduling: true,
            SupportsThreads: false,
            SupportedMediaTypes: ["video/mp4"],
            RequiresPacedHandover: true));
        YouTubeAnswers(new PlatformPublishResult(true, "https://youtu.be/x", "x", null));

        var options = new Mock<IOptionsMonitor<YouTubePublishingOptions>>();
        options.Setup(o => o.CurrentValue).Returns(new YouTubePublishingOptions { DailyUploadBudget = Budget });

        var services = new ServiceCollection();
        services.AddKeyedSingleton(Platform.YouTube, _youTube.Object);
        services.AddKeyedSingleton<IUploadPacer>(
            Platform.YouTube, new YouTubeUploadPacer(_db, options.Object, TimeProvider.System));
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        _db.Dispose();
    }

    [Fact]
    public async Task ABatchOverTheBudget_UploadsTheBudgetTodayAndSpreadsTheRest()
    {
        for (var i = 0; i < Budget * 2 + 1; i++)
            Assert.True((await SendAsync(Slot)).IsSuccess);

        Assert.Equal(Budget, _uploads);
        Assert.Equal([Budget, 1], _booked.GroupBy(at => at).OrderBy(g => g.Key).Select(g => g.Count()));
        Assert.All(_booked, at => Assert.True(at > DateTimeOffset.UtcNow));
    }

    // A clip with no slot goes out at once whatever the count says, but it is still one of the day's uploads.
    [Fact]
    public async Task ClipsPostedWithNoSlot_UseUpTheDayForTheNextScheduledClip()
    {
        for (var i = 0; i < Budget; i++)
            await SendAsync(slot: null);

        await SendAsync(Slot);

        Assert.Equal(Budget, _uploads);
        Assert.Single(_booked);
    }

    [Fact]
    public async Task FailedUploads_UseUpTheDayToo()
    {
        YouTubeAnswers(new PlatformPublishResult(false, null, null, "upload did not complete"));
        for (var i = 0; i < Budget; i++)
            Assert.False((await SendAsync(Slot)).IsSuccess);

        YouTubeAnswers(new PlatformPublishResult(true, "https://youtu.be/x", "x", null));
        await SendAsync(Slot);

        Assert.Equal(Budget, _uploads);
        Assert.Single(_booked);
    }

    // An upload can outlast the web proxy. The caller is gone by the time it ends, so the outcome is
    // never saved, and the caller sends the clip again.
    [Fact]
    public async Task UploadsWhoseCallerGaveUp_UseUpTheDayToo()
    {
        for (var i = 0; i < Budget; i++)
        {
            using var caller = new CancellationTokenSource();
            _youTube.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
                .Callback(() => { _uploads++; caller.Cancel(); })
                .ReturnsAsync(new PlatformPublishResult(false, null, null, "cancelled"));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SendAsync(Slot, caller.Token));

            // The next request gets a context of its own, without the row this one failed to save.
            _db.ChangeTracker.Clear();
        }

        Assert.Empty(_db.ContentPlatformPublishes);
        YouTubeAnswers(new PlatformPublishResult(true, "https://youtu.be/x", "x", null));

        await SendAsync(Slot);

        Assert.Equal(Budget, _uploads);
        Assert.Single(_booked);
    }

    private void YouTubeAnswers(PlatformPublishResult result) =>
        _youTube.Setup(c => c.PublishAsync(It.IsAny<PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
            .Callback(() => _uploads++)
            .ReturnsAsync(result);

    private Task<Result<PublishResult>> SendAsync(DateTimeOffset? slot, CancellationToken ct = default)
    {
        var capabilities = new PlatformCapabilityReader(_services);
        var scheduler = new Mock<IContentScheduler>();
        scheduler.Setup(s => s.SchedulePublish(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()))
            .Callback((Guid _, DateTimeOffset at) => _booked.Add(at))
            .Returns("job");

        var transformer = new Mock<IContentTransformer>();
        transformer.Setup(t => t.TransformAsync(
                It.IsAny<ContentEntity>(), It.IsAny<Platform>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("caption");

        var publisher = new ContentPublisher(_db, _services, transformer.Object, Mock.Of<IMediaHost>(),
            capabilities, NullLogger<ContentPublisher>.Instance);
        var handler = new PublishSocialClip.Handler(
            _db, publisher, new HandoverPlanner(capabilities, _services, TimeProvider.System), scheduler.Object);

        return handler.Handle(
            new PublishSocialClip.Command("Clip", "caption",
                new MediaAttachment([1, 2, 3], "clip.mp4", "video/mp4"), [Platform.YouTube], slot),
            ct);
    }
}
