using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services;
using Xunit;

namespace PBA.Infrastructure.Tests.Services;

public class SourcePollingServiceTests
{
    private static (SourcePollingService svc, ApplicationDbContext db) Build(
        Dictionary<IdeaSourceType, ISourceScraper> scrapers, SourcePollingOptions? opts = null)
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(ApplicationDbContext))).Returns(db);
        var keyed = provider.As<IKeyedServiceProvider>();
        keyed.Setup(p => p.GetKeyedService(typeof(ISourceScraper), It.IsAny<object>()))
            .Returns((Type _, object key) => scrapers.TryGetValue((IdeaSourceType)key, out var s) ? s : null);

        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(provider.Object);
        var factory = new Mock<IServiceScopeFactory>();
        factory.Setup(f => f.CreateScope()).Returns(scope.Object);

        var monitor = new Mock<IOptionsMonitor<SourcePollingOptions>>();
        monitor.Setup(m => m.CurrentValue).Returns(opts ?? new SourcePollingOptions());

        return (new SourcePollingService(factory.Object, monitor.Object, NullLogger<SourcePollingService>.Instance), db);
    }

    private static ISourceScraper StubScraper(params ScrapedItem[] items)
    {
        var m = new Mock<ISourceScraper>();
        m.Setup(s => s.FetchAsync(It.IsAny<IdeaSource>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);
        return m.Object;
    }

    private static IdeaSource Src(IdeaSourceType type, string name = "s") =>
        new() { Name = name, Type = type, Category = "C", IsEnabled = true, FeedUrl = "https://x/f" };

    [Fact]
    public async Task PollAsync_DispatchesByType_AndCreatesIdeas()
    {
        var item = new ScrapedItem("HN Story", "desc", "https://ex/1", null, DateTimeOffset.UtcNow);
        var (svc, db) = Build(new() { [IdeaSourceType.HackerNews] = StubScraper(item) });
        db.IdeaSources.Add(Src(IdeaSourceType.HackerNews, "HN"));
        await db.SaveChangesAsync();

        await svc.PollAsync(CancellationToken.None);

        var idea = Assert.Single(db.Ideas);
        Assert.Equal("HN Story", idea.Title);
        Assert.Equal("HN", idea.SourceName);
        Assert.Equal("C", idea.Category);
    }

    [Fact]
    public async Task PollAsync_DedupsAcrossPolls()
    {
        var item = new ScrapedItem("Dup", "d", "https://ex/same", null, DateTimeOffset.UtcNow);
        var (svc, db) = Build(new() { [IdeaSourceType.HackerNews] = StubScraper(item) });
        db.IdeaSources.Add(Src(IdeaSourceType.HackerNews));
        await db.SaveChangesAsync();

        await svc.PollAsync(CancellationToken.None);
        await svc.PollAsync(CancellationToken.None);

        Assert.Single(db.Ideas);
    }

    [Fact]
    public async Task PollAsync_NoScraperForType_SkipsWithoutThrowing()
    {
        var (svc, db) = Build(new());
        db.IdeaSources.Add(Src(IdeaSourceType.GitHub));
        await db.SaveChangesAsync();

        var ex = await Record.ExceptionAsync(() => svc.PollAsync(CancellationToken.None));
        Assert.Null(ex);
        Assert.Empty(db.Ideas);
    }

    [Fact]
    public async Task PollAsync_ScraperThrows_IncrementsFailureAndDisablesAtThreshold()
    {
        var throwing = new Mock<ISourceScraper>();
        throwing.Setup(s => s.FetchAsync(It.IsAny<IdeaSource>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));
        var (svc, db) = Build(new() { [IdeaSourceType.HackerNews] = throwing.Object },
            new SourcePollingOptions { MaxConsecutiveFailures = 1 });
        db.IdeaSources.Add(Src(IdeaSourceType.HackerNews));
        await db.SaveChangesAsync();

        await svc.PollAsync(CancellationToken.None);

        var src = Assert.Single(db.IdeaSources);
        Assert.False(src.IsEnabled);
        Assert.Equal(1, src.ConsecutiveFailures);
    }

    private static HttpRequestException ConnectionRefused() => new("Connection refused (host:443)");

    private static IdeaSource Named(string name) => Src(IdeaSourceType.RSS, name);

    /// <summary>Scraper that throws for the named sources and returns nothing new for the rest.</summary>
    private static ISourceScraper FailingFor(Func<string, bool> fails, Func<Exception> error)
    {
        var m = new Mock<ISourceScraper>();
        m.Setup(s => s.FetchAsync(It.IsAny<IdeaSource>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns((IdeaSource src, DateTimeOffset _, CancellationToken _) => fails(src.Name)
                ? Task.FromException<IReadOnlyList<ScrapedItem>>(error())
                : Task.FromResult<IReadOnlyList<ScrapedItem>>([]));
        return m.Object;
    }

    private static async Task<ApplicationDbContext> PollRepeatedly(ISourceScraper scraper, int cycles, params string[] names)
    {
        var (svc, db) = Build(new() { [IdeaSourceType.RSS] = scraper },
            new SourcePollingOptions { MaxConsecutiveFailures = 5 });
        db.IdeaSources.AddRange(names.Select(Named));
        await db.SaveChangesAsync();
        for (var i = 0; i < cycles; i++) await svc.PollAsync(CancellationToken.None);
        return db;
    }

    public static TheoryData<string> UnreachableErrors => new() { "refused", "timeout" };

    // An outage on our side makes nearly every feed unreachable at once. It says nothing about the feeds,
    // so it must never switch them off: nothing switches them back on. (2026-12-25: 100 sources lost.)
    // One source still "succeeds" because some scrapers return empty instead of throwing.
    [Theory]
    [MemberData(nameof(UnreachableErrors))]
    public async Task PollAsync_MostSourcesUnreachable_NeverDisablesAny(string kind)
    {
        Func<Exception> error = kind == "refused" ? ConnectionRefused : () => new TaskCanceledException("timed out");
        var db = await PollRepeatedly(FailingFor(n => n != "ok", error), cycles: 10, "a", "b", "c", "ok");

        Assert.All(db.IdeaSources, s => Assert.True(s.IsEnabled));
        Assert.All(db.IdeaSources, s => Assert.Equal(0, s.ConsecutiveFailures));
        Assert.Contains(db.IdeaSources, s => s.LastError != null);
    }

    [Fact]
    public async Task PollAsync_OneSourceUnreachableWhileOthersWork_StillDisablesIt()
    {
        var db = await PollRepeatedly(FailingFor(n => n == "dead", ConnectionRefused), cycles: 5, "a", "b", "dead");

        Assert.Equal("dead", Assert.Single(db.IdeaSources, s => !s.IsEnabled).Name);
    }

    // An HTTP error means the site answered, so our connection works and the failure is the feed's own.
    [Fact]
    public async Task PollAsync_MostSourcesReturnHttpErrors_StillDisablesThem()
    {
        var notFound = () => (Exception)new HttpRequestException("404", null, System.Net.HttpStatusCode.NotFound);
        var db = await PollRepeatedly(FailingFor(_ => true, notFound), cycles: 5, "a", "b");

        Assert.All(db.IdeaSources, s => Assert.False(s.IsEnabled));
    }

    [Fact]
    public async Task PollAsync_TwoFeedsCarryOneStoryOnEveryPoll_RecordsOneSightingEach()
    {
        var item = new ScrapedItem("Story", "d", "https://ex/shared", null, DateTimeOffset.UtcNow);
        var (svc, db) = Build(new() { [IdeaSourceType.RSS] = StubScraper(item) });
        db.IdeaSources.AddRange(Src(IdeaSourceType.RSS, "A"), Src(IdeaSourceType.RSS, "B"));
        await db.SaveChangesAsync();

        await svc.PollAsync(CancellationToken.None);
        await svc.PollAsync(CancellationToken.None);

        Assert.Single(db.Ideas);
        Assert.Equal(["A", "B"], db.IdeaSightings.Select(s => s.ReporterName).Order());
    }
}
