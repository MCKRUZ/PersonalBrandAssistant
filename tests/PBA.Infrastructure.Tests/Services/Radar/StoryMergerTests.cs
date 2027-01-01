using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PBA.Domain.Entities;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.Radar;
using Xunit;

namespace PBA.Infrastructure.Tests.Services.Radar;

public class StoryMergerTests
{
    private readonly string _database = Guid.NewGuid().ToString();

    private ApplicationDbContext Db(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(_database).AddInterceptors(interceptors).Options);

    private static StoryMerger Merger(ApplicationDbContext db, int batchSize = 40) => new(
        db, Options.Create(new ClusteringOptions { MaxItemsPerSweep = batchSize }),
        Mock.Of<IOptionsMonitor<RankingOptions>>(m => m.CurrentValue == new RankingOptions()),
        NullLogger<StoryMerger>.Instance);

    private static Idea Copy(int score) => new()
    {
        Title = $"Score {score}", SourceName = "S", DeduplicationKey = Guid.NewGuid().ToString(),
        DetectedAt = DateTimeOffset.UtcNow, Embedding = [1, 0], Score = score
    };

    [Fact]
    public async Task MergePendingAsync_MoreIdeasThanOneBatch_MergesThemAll()
    {
        using var db = Db();
        db.Ideas.AddRange(Copy(3), Copy(5), Copy(7));
        await db.SaveChangesAsync();

        await Merger(db, batchSize: 1).MergePendingAsync(CancellationToken.None);

        Assert.Equal(7, Assert.Single(db.Ideas, i => i.DuplicateOfId == null).Score);
    }

    // The regular merge, the brief and the alerts can all ask for a merge at once. Two runs working from the same
    // starting point would leave a copy pointing at another copy, which nothing repairs later.
    [Fact]
    public async Task MergePendingAsync_TwoRunsOverlap_NoCopyPointsAtAnotherCopy()
    {
        using var setup = Db();
        setup.Ideas.AddRange(Copy(3), Copy(5));
        await setup.SaveChangesAsync();

        var pause = new PauseBeforeSave();
        using var firstDb = Db(pause);
        using var secondDb = Db();
        var first = Merger(firstDb).MergePendingAsync(CancellationToken.None);
        await pause.Reached.Task;
        setup.Ideas.Add(Copy(9));
        await setup.SaveChangesAsync();

        var second = Task.Run(() => Merger(secondDb).MergePendingAsync(CancellationToken.None));
        await Task.WhenAny(second, Task.Delay(500));
        pause.Release.SetResult();
        await Task.WhenAll(first, second);

        using var result = Db();
        var ideas = await result.Ideas.ToListAsync();
        var story = Assert.Single(ideas, i => i.DuplicateOfId == null);
        Assert.Equal(9, story.Score);
        Assert.All(ideas.Where(i => i.Id != story.Id), i => Assert.Equal(story.Id, i.DuplicateOfId));
    }

    private sealed class PauseBeforeSave : SaveChangesInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Reached.TrySetResult();
            await Release.Task;
            return result;
        }
    }
}
