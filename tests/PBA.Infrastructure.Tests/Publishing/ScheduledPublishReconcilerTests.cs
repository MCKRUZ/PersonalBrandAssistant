using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Publishing;
using Xunit;

namespace PBA.Infrastructure.Tests.Publishing;

public class ScheduledPublishReconcilerTests : IDisposable
{
    private readonly ApplicationDbContext _dbContext;
    private readonly Mock<IContentPublisher> _publisher = new();
    private readonly Mock<ILogger<ScheduledPublishReconciler>> _logger = new();

    public ScheduledPublishReconcilerTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _dbContext = new ApplicationDbContext(options);
    }

    private ScheduledPublishReconciler CreateReconciler()
    {
        var services = new ServiceCollection();
        services.AddScoped<IContentPublisher>(_ => _publisher.Object);
        var provider = services.BuildServiceProvider();
        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();
        return new ScheduledPublishReconciler(scopeFactory, _logger.Object);
    }

    private Content CreateContent(ContentStatus status, DateTimeOffset? scheduledAt) =>
        new()
        {
            Title = $"Post-{Guid.NewGuid():N}",
            Body = "Content body",
            Status = status,
            PrimaryPlatform = Platform.Blog,
            ScheduledAt = scheduledAt
        };

    [Fact]
    public async Task QueryOverdueContentAsync_FindsOverdueScheduledContent()
    {
        var c1 = CreateContent(ContentStatus.Scheduled, DateTimeOffset.UtcNow.AddHours(-2));
        var c2 = CreateContent(ContentStatus.Scheduled, DateTimeOffset.UtcNow.AddHours(-1));
        _dbContext.Contents.AddRange(c1, c2);
        await _dbContext.SaveChangesAsync();

        var overdueIds = await ScheduledPublishReconciler.QueryOverdueContentAsync(_dbContext);

        Assert.Equal(2, overdueIds.Count);
        Assert.Contains(c1.Id, overdueIds);
        Assert.Contains(c2.Id, overdueIds);
    }

    // Overdue means the HAND-OVER is late, not the post. For a clip the platform releases later the
    // two are days apart, and sweeping on the post time would leave a missed hand-over untouched
    // until the moment it was meant to appear — too late to hand over at all, because the platform
    // would be asked to schedule something already in the past.
    [Fact]
    public async Task QueryOverdueContentAsync_FindsAClipWhoseHandoverHasPassedButPostHasNot()
    {
        var content = CreateContent(ContentStatus.Scheduled, DateTimeOffset.UtcNow.AddDays(7));
        content.HandoverAt = DateTimeOffset.UtcNow.AddHours(-2);
        _dbContext.Contents.Add(content);
        await _dbContext.SaveChangesAsync();

        var overdueIds = await ScheduledPublishReconciler.QueryOverdueContentAsync(_dbContext);

        Assert.Contains(content.Id, overdueIds);
    }

    // The mirror case: the post is due but the hand-over is not, so there is nothing to do yet.
    // Publishing here would hand the platform a clip days before the slot it was booked for.
    [Fact]
    public async Task QueryOverdueContentAsync_IgnoresAClipWhoseHandoverIsStillAhead()
    {
        var content = CreateContent(ContentStatus.Scheduled, DateTimeOffset.UtcNow.AddHours(-1));
        content.HandoverAt = DateTimeOffset.UtcNow.AddDays(3);
        _dbContext.Contents.Add(content);
        await _dbContext.SaveChangesAsync();

        var overdueIds = await ScheduledPublishReconciler.QueryOverdueContentAsync(_dbContext);

        Assert.DoesNotContain(content.Id, overdueIds);
    }

    // The sweep runs on every restart. A failure can be an attempt that landed but answered late, so
    // sweeping a failed clip would post a duplicate on the next deploy. Text posts keep the old behaviour,
    // and a clip rescheduled since it failed is due again.
    [Theory]
    [InlineData(ContentType.SocialClip, -1, false)]
    [InlineData(ContentType.SocialClip, -5, true)]
    [InlineData(ContentType.LinkedInPost, -1, true)]
    public async Task QueryOverdueContentAsync_LeavesAClipThatFailedAtItsSlotToAPerson(
        ContentType type, int failedHoursAgo, bool swept)
    {
        var content = CreateContent(ContentStatus.Scheduled, DateTimeOffset.UtcNow.AddHours(-2));
        content.ContentType = type;
        _dbContext.Contents.Add(content);
        _dbContext.ContentPlatformPublishes.Add(new ContentPlatformPublish
        {
            ContentId = content.Id,
            Platform = content.PrimaryPlatform,
            Status = PublishStatus.Failed,
            PublishedAt = DateTimeOffset.UtcNow.AddHours(failedHoursAgo)
        });
        await _dbContext.SaveChangesAsync();

        var overdueIds = await ScheduledPublishReconciler.QueryOverdueContentAsync(_dbContext);

        Assert.Equal(swept, overdueIds.Contains(content.Id));
    }

    // The other tests use the in-memory provider, which runs any LINQ. The sweep runs at startup, so a query
    // Postgres cannot translate would only show up on a deploy. Translation comes before the connection,
    // so the only error here should be the missing server.
    [Fact]
    public async Task QueryOverdueContentAsync_TranslatesToPostgres()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=1", o => o.UseVector())
            .Options;
        await using var postgres = new ApplicationDbContext(options);

        var error = await Record.ExceptionAsync(() => ScheduledPublishReconciler.QueryOverdueContentAsync(postgres));

        Assert.Contains("NpgsqlException", error!.ToString());
    }

    [Fact]
    public async Task ReconcileAsync_PublishesEachOverdueItem()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var overdueIds = new List<Guid> { id1, id2 };

        var reconciler = CreateReconciler();
        await reconciler.ReconcileAsync(overdueIds);

        _publisher.Verify(p => p.PublishAsync(id1), Times.Once);
        _publisher.Verify(p => p.PublishAsync(id2), Times.Once);
    }

    [Fact]
    public async Task QueryOverdueContentAsync_IgnoresAlreadyPublishedContent()
    {
        var content = CreateContent(ContentStatus.Published, DateTimeOffset.UtcNow.AddHours(-1));
        _dbContext.Contents.Add(content);
        await _dbContext.SaveChangesAsync();

        var overdueIds = await ScheduledPublishReconciler.QueryOverdueContentAsync(_dbContext);

        Assert.Empty(overdueIds);
    }

    [Fact]
    public async Task QueryOverdueContentAsync_IgnoresNonScheduledContent()
    {
        var content = CreateContent(ContentStatus.Approved, DateTimeOffset.UtcNow.AddHours(-1));
        _dbContext.Contents.Add(content);
        await _dbContext.SaveChangesAsync();

        var overdueIds = await ScheduledPublishReconciler.QueryOverdueContentAsync(_dbContext);

        Assert.Empty(overdueIds);
    }

    [Fact]
    public async Task QueryOverdueContentAsync_IgnoresFutureScheduledContent()
    {
        var content = CreateContent(ContentStatus.Scheduled, DateTimeOffset.UtcNow.AddHours(1));
        _dbContext.Contents.Add(content);
        await _dbContext.SaveChangesAsync();

        var overdueIds = await ScheduledPublishReconciler.QueryOverdueContentAsync(_dbContext);

        Assert.Empty(overdueIds);
    }

    [Fact]
    public async Task ReconcileAsync_DoesNotPublish_WhenListEmpty()
    {
        var reconciler = CreateReconciler();
        await reconciler.ReconcileAsync(Array.Empty<Guid>());

        _publisher.Verify(p => p.PublishAsync(It.IsAny<Guid>()), Times.Never);
    }

    public void Dispose() => _dbContext.Dispose();
}
