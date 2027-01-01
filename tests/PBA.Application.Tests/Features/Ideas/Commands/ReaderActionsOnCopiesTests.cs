using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.Content.Commands;
using PBA.Application.Features.Ideas.Commands;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Application.Tests.Features.Ideas.Commands;

// An alert or an open page can still point at an idea that has since become a copy. What the reader does there
// has to reach the story, or the brief repeats a dismissed story and a saved one stays hidden.
public class ReaderActionsOnCopiesTests
{
    [Fact]
    public Task DismissIdea_OnACopy_DismissesTheStory() => AssertStoryBecomesAsync(IdeaStatus.Dismissed,
        (db, copyId) => new DismissIdea.Handler(db).Handle(new DismissIdea.Command(copyId), CancellationToken.None));

    [Fact]
    public async Task SaveIdea_OnACopy_SavesTheStory()
    {
        var (db, story) = await AssertStoryBecomesAsync(IdeaStatus.Saved, (db, copyId) =>
            new SaveIdea.Handler(db).Handle(new SaveIdea.Command { IdeaId = copyId, Notes = "N" }, CancellationToken.None));

        Assert.Equal(story.Id, (await db.SavedIdeas.SingleAsync()).IdeaId);
    }

    [Fact]
    public async Task CreateContentFromIdea_OnACopy_MarksTheStoryUsedAndKeepsTheCopysText()
    {
        var (db, _) = await AssertStoryBecomesAsync(IdeaStatus.Used, (db, copyId) =>
            new CreateContentFromIdea.Handler(db).Handle(
                new CreateContentFromIdea.Command(copyId, ContentType.Blog, Platform.LinkedIn), CancellationToken.None));

        Assert.Equal("Copy", (await db.Contents.SingleAsync()).Title);
    }

    [Fact]
    public async Task CreateContent_OnACopy_MarksTheStoryUsedAndKeepsTheCopysText()
    {
        var (db, _) = await AssertStoryBecomesAsync(IdeaStatus.Used, (db, copyId) =>
            new CreateContent.Handler(db).Handle(
                new CreateContent.Command(string.Empty, ContentType.Blog, Platform.LinkedIn, copyId, []),
                CancellationToken.None));

        Assert.Equal("Copy", (await db.Contents.SingleAsync()).Title);
    }

    private static async Task<(ApplicationDbContext Db, Idea Story)> AssertStoryBecomesAsync(
        IdeaStatus expected, Func<ApplicationDbContext, Guid, Task> act)
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var story = new Idea { Title = "Story", DeduplicationKey = "s", SourceName = "S" };
        var copy = new Idea { Title = "Copy", DeduplicationKey = "c", SourceName = "S", DuplicateOfId = story.Id };
        db.Ideas.AddRange(story, copy);
        await db.SaveChangesAsync();

        await act(db, copy.Id);

        Assert.Equal(expected, story.Status);
        return (db, story);
    }
}
