using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.Ideas.Commands;
using PBA.Domain.Entities;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Application.Tests.Features.Ideas.Commands;

public class MarkIdeasHeardTests
{
    private static ApplicationDbContext NewDb() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Idea NewIdea(Guid? duplicateOf = null) => new()
    {
        Title = "T", SourceName = "S", DeduplicationKey = Guid.NewGuid().ToString(),
        DetectedAt = DateTimeOffset.UtcNow, DuplicateOfId = duplicateOf
    };

    private static async Task<MarkIdeasHeard.Response> HearAsync(ApplicationDbContext db, params Guid[] ids)
    {
        var result = await new MarkIdeasHeard.Handler(db).Handle(new MarkIdeasHeard.Command(ids), CancellationToken.None);
        Assert.True(result.IsSuccess);
        return result.Value!;
    }

    [Fact]
    public async Task Handle_CopyOfAStory_MarksTheStoryItself()
    {
        await using var db = NewDb();
        var primary = NewIdea();
        var copy = NewIdea(primary.Id);
        db.Ideas.AddRange(primary, copy);
        await db.SaveChangesAsync();

        Assert.Equal(1, (await HearAsync(db, copy.Id)).Heard);

        Assert.NotNull(db.Ideas.Single(i => i.Id == primary.Id).HeardAt);
    }

    [Fact]
    public async Task Handle_HeardAgain_KeepsTheFirstTime()
    {
        await using var db = NewDb();
        var first = DateTimeOffset.UtcNow.AddDays(-1);
        var idea = NewIdea();
        idea.HeardAt = first;
        db.Ideas.Add(idea);
        await db.SaveChangesAsync();

        await HearAsync(db, idea.Id);

        Assert.Equal(first, db.Ideas.Single().HeardAt);
    }

    [Fact]
    public async Task Handle_UnknownId_IsReportedAndTheRestAreStillMarked()
    {
        await using var db = NewDb();
        var idea = NewIdea();
        db.Ideas.Add(idea);
        await db.SaveChangesAsync();
        var unknown = Guid.NewGuid();

        var response = await HearAsync(db, idea.Id, unknown);

        Assert.Equal(1, response.Heard);
        Assert.Equal(unknown, Assert.Single(response.NotFound));
    }

    [Fact]
    public void Validator_RejectsEmptyAndOversizedLists()
    {
        var validator = new MarkIdeasHeard.Validator();
        var tooMany = Enumerable.Range(0, MarkIdeasHeard.MaxIds + 1).Select(_ => Guid.NewGuid()).ToList();

        Assert.False(validator.Validate(new MarkIdeasHeard.Command([])).IsValid);
        Assert.False(validator.Validate(new MarkIdeasHeard.Command(tooMany)).IsValid);
        Assert.True(validator.Validate(new MarkIdeasHeard.Command([Guid.NewGuid()])).IsValid);
    }
}
