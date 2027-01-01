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
using PBA.Infrastructure.Services.Radar;
using Xunit;

namespace PBA.Infrastructure.Tests.Services.Radar;

public class DigestServiceTests
{
    // Use mock scope so scope.Dispose() does not dispose the shared db instance.
    // Writer is resolved from the provider (not constructor) per Correction 1.
    // Mirrors IdeaScoringServiceTests.Build harness pattern.
    private static (DigestService svc, ApplicationDbContext db, Mock<IDigestWriter> writer, Mock<IDeliveryDispatcher> dispatcher) Build(DigestOptions options)
    {
        var dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new ApplicationDbContext(dbOptions);
        var writer = new Mock<IDigestWriter>();
        var dispatcher = new Mock<IDeliveryDispatcher>();

        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider.Setup(p => p.GetService(typeof(ApplicationDbContext))).Returns(db);
        serviceProvider.Setup(p => p.GetService(typeof(StoryMerger))).Returns(new StoryMerger(
            db, Options.Create(new ClusteringOptions()),
            Mock.Of<IOptionsMonitor<RankingOptions>>(m => m.CurrentValue == new RankingOptions()),
            NullLogger<StoryMerger>.Instance));
        serviceProvider.Setup(p => p.GetService(typeof(IDigestWriter))).Returns(writer.Object);
        serviceProvider.Setup(p => p.GetService(typeof(IDeliveryDispatcher))).Returns(dispatcher.Object);

        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(serviceProvider.Object);

        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(f => f.CreateScope()).Returns(scope.Object);

        var svc = new DigestService(scopeFactory.Object, Options.Create(options), NullLogger<DigestService>.Instance);
        return (svc, db, writer, dispatcher);
    }

    private static Idea Scored(int score, Guid? dupOf = null) => new()
    {
        Title = Guid.NewGuid().ToString(), SourceName = "S", DeduplicationKey = Guid.NewGuid().ToString(),
        Status = IdeaStatus.New, DetectedAt = DateTimeOffset.UtcNow, Score = score,
        ScoredAt = DateTimeOffset.UtcNow, Summary = "summary", DuplicateOfId = dupOf
    };

    // A scored idea attached to a Microsoft-owned source. Category stays topical; the flag drives the brief.
    private static Idea MicrosoftScored(int score)
    {
        var source = new IdeaSource { Name = "Azure Blog", Category = "Azure/Cloud", IsMicrosoftSource = true, FeedUrl = "https://x/feed" };
        var idea = Scored(score);
        idea.IdeaSourceId = source.Id;
        idea.IdeaSource = source;
        return idea;
    }

    // Default writer copy covering the first two ranks; extra ranks fall back to empty whyItMatters.
    private static void SetupWriter(Mock<IDigestWriter> writer) =>
        writer.Setup(w => w.WriteAsync(It.IsAny<IReadOnlyList<DigestInput>>(), It.IsAny<DigestKind>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<DigestInput> inp, DigestKind kind, CancellationToken _) =>
                new DigestCopy($"{kind} Brief", "Intro",
                    inp.Select(i => new DigestItemCopy(i.Index, $"Why {i.Index}")).ToList()));

    [Fact]
    public async Task GenerateDigestAsync_TopScoredPrimaries_CreatesDigestItemsAndFeedAlert()
    {
        var (svc, db, writer, _) = Build(new DigestOptions { TopN = 8, LookbackHours = 24 });
        var a = Scored(9); var b = Scored(7);
        db.Ideas.AddRange(a, b);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        var digest = db.Digests.Include(d => d.Items).Single(d => d.Kind == DigestKind.Main);
        Assert.Equal(2, digest.Items.Count);
        Assert.Equal(1, digest.Items.Single(i => i.IdeaId == a.Id).Rank); // highest score ranked 1
        Assert.Equal(2, digest.Items.Single(i => i.IdeaId == b.Id).Rank);
        Assert.Single(db.FeedItems.Where(f => f.Type == FeedItemType.SystemNotification));
    }

    [Fact]
    public async Task GenerateDigestAsync_AfterPersist_DispatchesDigestNotificationWithItems()
    {
        var (svc, db, writer, dispatcher) = Build(new DigestOptions { TopN = 8, LookbackHours = 24 });
        db.Ideas.AddRange(Scored(9), Scored(7));
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        dispatcher.Verify(d => d.DispatchAsync(
            It.Is<DeliveryNotification>(n => n.Kind == DeliveryKind.Digest && n.Items.Count == 2),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GenerateDigestAsync_NoScoredIdeas_DoesNotDispatch()
    {
        var (svc, db, _, dispatcher) = Build(new DigestOptions());

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        dispatcher.Verify(d => d.DispatchAsync(It.IsAny<DeliveryNotification>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GenerateDigestAsync_ExcludesDuplicates()
    {
        var (svc, db, writer, _) = Build(new DigestOptions { TopN = 8 });
        var primary = Scored(9);
        db.Ideas.Add(primary);
        await db.SaveChangesAsync();
        db.Ideas.Add(Scored(10, dupOf: primary.Id)); // duplicate, must be excluded despite higher score
        await db.SaveChangesAsync();

        DigestInput[]? captured = null;
        writer.Setup(w => w.WriteAsync(It.IsAny<IReadOnlyList<DigestInput>>(), It.IsAny<DigestKind>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<DigestInput>, DigestKind, CancellationToken>((inp, _, _) => captured = inp.ToArray())
            .ReturnsAsync(new DigestCopy("t", "i", new List<DigestItemCopy> { new(0, "w") }));

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Single(captured!);
    }

    [Fact]
    public async Task GenerateDigestAsync_DigestForDateExists_SkipsAndDoesNotCallWriter()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.UtcDateTime);
        db.Digests.Add(new Digest { Date = today, Title = "x", Intro = "y", CreatedAt = DateTimeOffset.UtcNow });
        db.Ideas.Add(Scored(9));
        await db.SaveChangesAsync();

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        // Main is guarded by the existing row; no Microsoft-source ideas, so that pass produces nothing.
        writer.Verify(w => w.WriteAsync(It.IsAny<IReadOnlyList<DigestInput>>(), It.IsAny<DigestKind>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Single(db.Digests);
    }

    [Fact]
    public async Task GenerateDigestAsync_NoScoredIdeas_DoesNothing()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Empty(db.Digests);
        writer.Verify(w => w.WriteAsync(It.IsAny<IReadOnlyList<DigestInput>>(), It.IsAny<DigestKind>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GenerateDigestAsync_WriterReturnsFewerItems_MissingWhyItMattersIsEmpty()
    {
        var (svc, db, writer, _) = Build(new DigestOptions { TopN = 8, LookbackHours = 24 });
        var a = Scored(9); var b = Scored(7);
        db.Ideas.AddRange(a, b);
        await db.SaveChangesAsync();

        // Writer only returns copy for index 0 — index 1 is absent
        writer.Setup(w => w.WriteAsync(It.IsAny<IReadOnlyList<DigestInput>>(), It.IsAny<DigestKind>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DigestCopy("Brief", "Intro", new List<DigestItemCopy> { new(0, "Why A") }));

        var exception = await Record.ExceptionAsync(() =>
            svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None));

        Assert.Null(exception);

        var digest = db.Digests.Include(d => d.Items).Single(d => d.Kind == DigestKind.Main);
        Assert.Equal(2, digest.Items.Count);

        var rank2Item = digest.Items.Single(i => i.Rank == 2);
        Assert.Equal(string.Empty, rank2Item.WhyItMatters);
    }

    [Fact]
    public async Task GenerateDigestAsync_MicrosoftSourceItems_CreatesMicrosoftDigestWithOnlyThoseItems()
    {
        var (svc, db, writer, _) = Build(new DigestOptions { TopN = 8, LookbackHours = 24 });
        var ms = MicrosoftScored(9);
        var general = Scored(8); // higher-ranked-looking but not Microsoft-sourced
        db.Ideas.AddRange(ms, general);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        var msDigest = db.Digests.Include(d => d.Items).Single(d => d.Kind == DigestKind.Microsoft);
        Assert.Equal(DigestKind.Microsoft, msDigest.Kind);
        var item = Assert.Single(msDigest.Items);
        Assert.Equal(ms.Id, item.IdeaId); // the general idea is excluded from the Microsoft brief

        var mainDigest = db.Digests.Include(d => d.Items).Single(d => d.Kind == DigestKind.Main);
        Assert.Equal(2, mainDigest.Items.Count); // Main still includes everything
    }

    [Fact]
    public async Task GenerateDigestAsync_NoMicrosoftItems_DoesNotCreateMicrosoftDigest()
    {
        var (svc, db, writer, _) = Build(new DigestOptions { TopN = 8, LookbackHours = 24 });
        db.Ideas.AddRange(Scored(9), Scored(7));
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.DoesNotContain(db.Digests, d => d.Kind == DigestKind.Microsoft);
    }

    [Fact]
    public async Task GenerateDigestAsync_MicrosoftBrief_DoesNotDispatchOrAddFeedItem()
    {
        var (svc, db, writer, dispatcher) = Build(new DigestOptions { TopN = 8, LookbackHours = 24 });
        db.Ideas.Add(MicrosoftScored(9)); // ONLY a Microsoft item — Main and Microsoft both build from it
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        // Both briefs exist, but delivery + feed notification fire once (Main only).
        Assert.Equal(2, db.Digests.Count());
        dispatcher.Verify(d => d.DispatchAsync(It.IsAny<DeliveryNotification>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(db.FeedItems.Where(f => f.Type == FeedItemType.SystemNotification));
    }

    // A story often reaches a feed a day or more after it was published. It is still news to the reader.
    [Fact]
    public async Task GenerateDigestAsync_StoryArrivedLongAfterPublication_IsIncluded()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var late = Scored(9);
        late.DetectedAt = DateTimeOffset.UtcNow.AddHours(-40);
        db.Ideas.Add(late);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(late.Id, Assert.Single(db.DigestItems).IdeaId);
    }

    [Fact]
    public async Task GenerateDigestAsync_StoryInYesterdaysBrief_IsNotRepeated()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var now = DateTimeOffset.UtcNow;
        var told = Scored(9);
        told.ScoredAt = now.AddHours(-23);
        db.Ideas.Add(told);
        db.Digests.Add(PastBrief(now.AddHours(-22), DigestKind.Main, told));
        var fresh = Scored(7);
        db.Ideas.Add(fresh);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(now.AddDays(1).AddHours(-1), CancellationToken.None);

        var today = db.Digests.Include(d => d.Items).OrderByDescending(d => d.CreatedAt).First();
        Assert.Equal(fresh.Id, Assert.Single(today.Items).IdeaId);
    }

    [Theory]
    [InlineData("heard")]
    [InlineData("briefed")]
    public async Task GenerateDigestAsync_CopyOfAKnownStoryNotYetCompared_IsNotBriefedAsNew(string how)
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var now = DateTimeOffset.UtcNow;
        var known = Scored(7);
        known.Embedding = [1, 0];
        known.ClusteredAt = now.AddHours(-20);
        if (how == "heard") known.HeardAt = now.AddHours(-20);
        else db.Digests.Add(PastBrief(now.AddDays(-1), DigestKind.Main, known));
        var copy = Scored(9);
        copy.Embedding = [1, 0];
        db.Ideas.AddRange(known, copy);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(now, CancellationToken.None);

        Assert.DoesNotContain(db.DigestItems, i => i.IdeaId == copy.Id);
    }

    [Fact]
    public async Task GenerateDigestAsync_MicrosoftStoryRepresentedByAnotherFeedsCopy_StaysInTheMicrosoftBrief()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var primary = Scored(9);
        var microsoftCopy = MicrosoftScored(5);
        microsoftCopy.DuplicateOfId = primary.Id;
        db.Ideas.AddRange(primary, microsoftCopy);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        var brief = Assert.Single(db.Digests.Include(d => d.Items), d => d.Kind == DigestKind.Microsoft);
        Assert.Equal(primary.Id, Assert.Single(brief.Items).IdeaId);
    }

    // New coverage is a reason to look again at a story that an earlier brief had no room for.
    [Fact]
    public async Task GenerateDigestAsync_PassedOverStoryGetsNewCoverage_IsConsideredAgain()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var now = DateTimeOffset.UtcNow;
        var briefed = Scored(9);
        db.Digests.Add(PastBrief(now.AddDays(-1), DigestKind.Main, briefed));
        var passedOver = Scored(6);
        passedOver.ScoredAt = now.AddDays(-2);
        var newCoverage = Scored(6);
        newCoverage.DuplicateOfId = passedOver.Id;
        db.Ideas.AddRange(briefed, passedOver, newCoverage);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(now, CancellationToken.None);

        var today = db.Digests.Include(d => d.Items).OrderByDescending(d => d.CreatedAt).First();
        Assert.Equal(passedOver.Id, Assert.Single(today.Items).IdeaId);
    }

    [Fact]
    public async Task GenerateDigestAsync_DismissedStoryGetsNewCoverage_StaysOut()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var dismissed = Scored(8);
        dismissed.Status = IdeaStatus.Dismissed;
        var newCoverage = Scored(8);
        newCoverage.DuplicateOfId = dismissed.Id;
        db.Ideas.AddRange(dismissed, newCoverage);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Empty(db.Digests);
    }

    private static Digest PastBrief(DateTimeOffset createdAt, DigestKind kind, params Idea[] ideas) => new()
    {
        Date = DateOnly.FromDateTime(createdAt.UtcDateTime), Kind = kind, Title = "Past", Intro = "Past",
        ItemCount = ideas.Length, CreatedAt = createdAt,
        Items = ideas.Select((idea, i) => new DigestItem
        {
            IdeaId = idea.Id, Rank = i + 1, Score = idea.Score ?? 0, WhyItMatters = "why"
        }).ToList()
    };

    // Adding a feed brings in its whole back catalogue at once; none of that is today's news.
    [Fact]
    public async Task GenerateDigestAsync_OldStoriesFromANewlyAddedFeed_AreLeftOut()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var archive = Scored(10);
        archive.DetectedAt = DateTimeOffset.UtcNow.AddDays(-8);
        db.Ideas.Add(archive);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Empty(db.Digests);
    }

    [Fact]
    public async Task GenerateDigestAsync_HeardStory_IsLeftOut()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var heard = Scored(10);
        heard.HeardAt = DateTimeOffset.UtcNow;
        var unheard = Scored(6);
        db.Ideas.AddRange(heard, unheard);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(unheard.Id, Assert.Single(db.DigestItems).IdeaId);
    }

    // After three days without briefs, everything scored in those days is still owed to the reader.
    [Fact]
    public async Task GenerateDigestAsync_BriefsWereMissedForDays_CoversTheWholeGap()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var now = DateTimeOffset.UtcNow;
        var briefed = Scored(8);
        db.Ideas.Add(briefed);
        db.Digests.Add(PastBrief(now.AddDays(-4), DigestKind.Main, briefed));
        var duringGap = Scored(8);
        duringGap.DetectedAt = duringGap.ScoredAt!.Value.AddDays(-3);
        duringGap.ScoredAt = now.AddDays(-3);
        var beforeLastBrief = Scored(9);
        beforeLastBrief.ScoredAt = now.AddDays(-5);
        db.Ideas.AddRange(duringGap, beforeLastBrief);
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(now, CancellationToken.None);

        var today = db.Digests.Include(d => d.Items).OrderByDescending(d => d.CreatedAt).First();
        Assert.Equal(duringGap.Id, Assert.Single(today.Items).IdeaId);
    }

    [Fact]
    public async Task GenerateDigestAsync_StoryOnlyInTheMainBrief_CanStillLeadTheMicrosoftBrief()
    {
        var (svc, db, writer, _) = Build(new DigestOptions());
        var now = DateTimeOffset.UtcNow;
        var story = MicrosoftScored(9);
        db.Ideas.Add(story);
        db.Digests.Add(PastBrief(now.AddDays(-1), DigestKind.Main, story));
        await db.SaveChangesAsync();
        SetupWriter(writer);

        await svc.GenerateDigestAsync(now, CancellationToken.None);

        var today = Assert.Single(db.Digests.Include(d => d.Items), d => d.CreatedAt == now);
        Assert.Equal(DigestKind.Microsoft, today.Kind);
        Assert.Equal(story.Id, Assert.Single(today.Items).IdeaId);
    }
}
