using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.Radar;
using Xunit;

namespace PBA.Infrastructure.Tests.Services.Radar;

public class IdeaDedupServiceTests
{
    private static (IdeaDedupService svc, ApplicationDbContext db) Build(
        ClusteringOptions options, RankingOptions ranking)
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var sp = new Mock<IServiceProvider>();
        var monitor = Mock.Of<IOptionsMonitor<RankingOptions>>(m => m.CurrentValue == ranking);
        sp.Setup(p => p.GetService(typeof(StoryMerger))).Returns(
            new StoryMerger(db, Options.Create(options), monitor, NullLogger<StoryMerger>.Instance));
        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(sp.Object);
        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(f => f.CreateScope()).Returns(scope.Object);

        var svc = new IdeaDedupService(scopeFactory.Object, Options.Create(options),
            NullLogger<IdeaDedupService>.Instance);
        return (svc, db);
    }

    private static Idea Embedded(float[] embedding, int score = 5) => new()
    {
        Title = Guid.NewGuid().ToString(), SourceName = "S", DeduplicationKey = Guid.NewGuid().ToString(),
        Status = IdeaStatus.New, DetectedAt = DateTimeOffset.UtcNow, Embedding = embedding, Score = score,
        DuplicateOfId = null, ClusteredAt = null
    };

    private static ClusteringOptions Opts() => new() { LookbackHours = 48, MaxItemsPerSweep = 40 };
    private static RankingOptions Ranking(double threshold = 0.85) => new() { DedupThreshold = threshold };

    [Fact]
    public async Task DedupBatchAsync_SimilarPair_IsGrouped_DissimilarIsNot()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var a = Embedded(new float[] { 1, 0 }, score: 8);
        var b = Embedded(new float[] { 1, 0 }, score: 5);    // cosine 1 with a -> duplicate
        var c = Embedded(new float[] { 0, 1 }, score: 7);    // cosine 0 with both -> standalone
        db.Ideas.AddRange(a, b, c);
        await db.SaveChangesAsync();

        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Equal(a.Id, db.Ideas.Single(i => i.Id == b.Id).DuplicateOfId);
        Assert.Null(db.Ideas.Single(i => i.Id == a.Id).DuplicateOfId);
        Assert.Null(db.Ideas.Single(i => i.Id == c.Id).DuplicateOfId);
        Assert.All(db.Ideas, i => Assert.NotNull(i.ClusteredAt));
    }

    [Fact]
    public async Task DedupBatchAsync_HighestBrandFit_IsPrimary()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var low = Embedded(new float[] { 1, 0 }, score: 4);
        var high = Embedded(new float[] { 1, 0 }, score: 9);
        db.Ideas.AddRange(low, high);
        await db.SaveChangesAsync();

        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Equal(high.Id, db.Ideas.Single(i => i.Id == low.Id).DuplicateOfId);
        Assert.Null(db.Ideas.Single(i => i.Id == high.Id).DuplicateOfId);
    }

    [Fact]
    public async Task DedupBatchAsync_IdeaNotEmbeddedYet_WaitsWithoutHoldingUpTheOthers()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var a = Embedded(new float[] { 1, 0 });
        var b = Embedded(new float[] { 1, 0 });
        var unembedded = new Idea
        {
            Title = "U", SourceName = "S", DeduplicationKey = Guid.NewGuid().ToString(),
            Status = IdeaStatus.New, DetectedAt = DateTimeOffset.UtcNow, Embedding = null
        };
        db.Ideas.AddRange(a, b, unembedded);
        await db.SaveChangesAsync();

        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Single(db.Ideas, i => i.DuplicateOfId != null);
        Assert.Null(unembedded.ClusteredAt);

        // Once embedded, it takes its place in the story, as the primary when it is the best copy.
        unembedded.Embedding = [1, 0];
        unembedded.Score = 9;
        await db.SaveChangesAsync();
        await svc.DedupBatchAsync(CancellationToken.None);
        Assert.Equal(unembedded.Id, Assert.Single(db.Ideas, i => i.DuplicateOfId == null).Id);
    }

    [Fact]
    public async Task DedupBatchAsync_EarlierStoriesAndCopies_AreNotReGroupedWithEachOther()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var earlier = DateTimeOffset.UtcNow.AddHours(-1);
        var alreadyDup = Embedded(new float[] { 1, 0 });
        alreadyDup.DuplicateOfId = Guid.NewGuid();
        var firstStory = Embedded(new float[] { 1, 0 });
        var secondStory = Embedded(new float[] { 1, 0 });
        firstStory.ClusteredAt = secondStory.ClusteredAt = earlier;
        db.Ideas.AddRange(alreadyDup, firstStory, secondStory, Embedded(new float[] { 0, 1 }));
        await db.SaveChangesAsync();
        var originalTarget = alreadyDup.DuplicateOfId;

        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Equal(originalTarget, db.Ideas.Single(i => i.Id == alreadyDup.Id).DuplicateOfId);
        Assert.Null(db.Ideas.Single(i => i.Id == firstStory.Id).DuplicateOfId);
        Assert.Null(db.Ideas.Single(i => i.Id == secondStory.Id).DuplicateOfId);
    }

    [Fact]
    public async Task DedupBatchAsync_RespectsLookbackWindow()
    {
        var (svc, db) = Build(new ClusteringOptions { LookbackHours = 24, MaxItemsPerSweep = 40 }, Ranking());
        var inWindow = Embedded(new float[] { 1, 0 }, score: 8);
        var outOfWindow = Embedded(new float[] { 1, 0 }, score: 5);
        outOfWindow.DetectedAt = DateTimeOffset.UtcNow.AddHours(-48); // older than lookback
        db.Ideas.AddRange(inWindow, outOfWindow);
        await db.SaveChangesAsync();

        await svc.DedupBatchAsync(CancellationToken.None);

        // out-of-window excluded -> only one candidate -> no grouping
        Assert.Null(db.Ideas.Single(i => i.Id == inWindow.Id).DuplicateOfId);
        Assert.Null(db.Ideas.Single(i => i.Id == outOfWindow.Id).DuplicateOfId);
    }

    // Copies of one story rarely arrive in the same sweep: a newsletter repeats yesterday's headline.
    [Fact]
    public async Task DedupBatchAsync_CopyArrivesInALaterSweep_JoinsTheProcessedStory()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var original = Embedded(new float[] { 1, 0 }, score: 8);
        db.Ideas.AddRange(original, Embedded(new float[] { 0, 1 }));
        await db.SaveChangesAsync();
        await svc.DedupBatchAsync(CancellationToken.None);
        Assert.NotNull(db.Ideas.Single(i => i.Id == original.Id).ClusteredAt);

        var copy = Embedded(new float[] { 1, 0 }, score: 5);
        db.Ideas.Add(copy);
        await db.SaveChangesAsync();
        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Equal(original.Id, db.Ideas.Single(i => i.Id == copy.Id).DuplicateOfId);
        Assert.Null(db.Ideas.Single(i => i.Id == original.Id).DuplicateOfId);
    }

    // Otherwise a strong new write-up would be hidden behind a weak first mention.
    [Fact]
    public async Task DedupBatchAsync_LaterCopyScoresHigher_TakesOverTheStoryAndItsCopies()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var (weak, weakCopy) = await ProcessedPairAsync(svc, db);

        var strong = Embedded(new float[] { 1, 0 }, score: 9);
        db.Ideas.Add(strong);
        await db.SaveChangesAsync();
        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Null(db.Ideas.Single(i => i.Id == strong.Id).DuplicateOfId);
        Assert.Equal(strong.Id, db.Ideas.Single(i => i.Id == weak.Id).DuplicateOfId);
        Assert.Equal(strong.Id, db.Ideas.Single(i => i.Id == weakCopy.Id).DuplicateOfId);
    }

    // The primary can change, but what the reader already knows must stay with the story, whichever copy carries it.
    [Theory]
    [InlineData(9)]
    [InlineData(2)]
    public async Task DedupBatchAsync_StoryAlreadyHeardAndAlerted_StaysSoWhicheverCopyRepresentsIt(int laterScore)
    {
        var (svc, db) = Build(Opts(), Ranking());
        var (known, _) = await ProcessedPairAsync(svc, db);
        var knownSince = DateTimeOffset.UtcNow.AddHours(-3);
        known.HeardAt = known.AlertedAt = knownSince;
        var later = Embedded(new float[] { 1, 0 }, score: laterScore);
        db.Ideas.Add(later);
        await db.SaveChangesAsync();

        await svc.DedupBatchAsync(CancellationToken.None);

        var story = Assert.Single(db.Ideas, i => i.DuplicateOfId == null);
        Assert.Equal(knownSince, story.HeardAt);
        Assert.Equal(knownSince, story.AlertedAt);
    }

    // Ideas alerted before they were compared still have to be merged.
    [Fact]
    public async Task DedupBatchAsync_CopiesAlertedBeforeTheSweep_AreStillMerged()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var first = Embedded(new float[] { 1, 0 }, score: 9);
        var second = Embedded(new float[] { 1, 0 }, score: 9);
        first.AlertedAt = second.AlertedAt = DateTimeOffset.UtcNow;
        db.Ideas.AddRange(first, second);
        await db.SaveChangesAsync();

        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Single(db.Ideas, i => i.DuplicateOfId == null);
    }

    // Copies are hidden from the Idea Bank, so a saved idea must never become one.
    [Fact]
    public async Task DedupBatchAsync_SavedIdea_StaysVisibleEvenWhenACopyScoresHigher()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var (saved, _) = await ProcessedPairAsync(svc, db);
        saved.Status = IdeaStatus.Saved;
        var strong = Embedded(new float[] { 1, 0 }, score: 9);
        db.Ideas.Add(strong);
        await db.SaveChangesAsync();

        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Equal(saved.Id, db.Ideas.Single(i => i.Id == strong.Id).DuplicateOfId);
        Assert.Null(db.Ideas.Single(i => i.Id == saved.Id).DuplicateOfId);
    }

    // The story ages out before its later copies do, and a new copy can still match one of those.
    [Fact]
    public async Task DedupBatchAsync_StoryAgedOutButItsCopyDidNot_NewCopyStillJoinsTheStory()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var (story, _) = await ProcessedPairAsync(svc, db);
        story.DetectedAt = DateTimeOffset.UtcNow.AddHours(-72);
        var later = Embedded(new float[] { 1, 0 }, score: 4);
        db.Ideas.Add(later);
        await db.SaveChangesAsync();

        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Equal(story.Id, later.DuplicateOfId);
    }

    // Scoring is slower than embedding. A copy merged before it has a score is judged as a zero and hidden for good.
    [Fact]
    public async Task DedupBatchAsync_IdeaNotScoredYet_WaitsSoTheBestCopyCanWin()
    {
        var (svc, db) = Build(Opts(), Ranking());
        var weak = Embedded(new float[] { 1, 0 }, score: 3);
        var strong = Embedded(new float[] { 1, 0 });
        strong.Score = null;
        db.Ideas.AddRange(weak, strong);
        await db.SaveChangesAsync();
        await svc.DedupBatchAsync(CancellationToken.None);

        strong.Score = 9;
        await db.SaveChangesAsync();
        await svc.DedupBatchAsync(CancellationToken.None);

        Assert.Null(strong.DuplicateOfId);
        Assert.Equal(strong.Id, weak.DuplicateOfId);
    }

    private static async Task<(Idea Primary, Idea Copy)> ProcessedPairAsync(IdeaDedupService svc, ApplicationDbContext db)
    {
        var primary = Embedded(new float[] { 1, 0 }, score: 5);
        var copy = Embedded(new float[] { 1, 0 }, score: 3);
        db.Ideas.AddRange(primary, copy);
        await db.SaveChangesAsync();
        await svc.DedupBatchAsync(CancellationToken.None);
        Assert.Equal(primary.Id, copy.DuplicateOfId);
        return (primary, copy);
    }
}
