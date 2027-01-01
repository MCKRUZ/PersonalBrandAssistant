using Microsoft.EntityFrameworkCore;
using PBA.Application.Common;
using PBA.Application.Features.Ideas;
using PBA.Domain.Entities;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Application.Tests.Features.Ideas;

public class StoryRecorderTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 4, 12, 0, 0, TimeSpan.Zero);

    private static ApplicationDbContext NewDb() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static StoryReporter Feed(string name) =>
        StoryReporter.FromFeed(new IdeaSource { Name = name, Category = "C" });

    private static ReportedStory Story(string url, string title = "T") => new(title, null, url, null, "C", Now.AddHours(-3));

    private static async Task<int> RecordAsync(
        ApplicationDbContext db, StoryReporter reporter, DateTimeOffset now, params ReportedStory[] stories)
    {
        var added = await StoryRecorder.RecordAsync(db, reporter, stories, now, CancellationToken.None);
        await db.SaveChangesAsync();
        return added.Count;
    }

    [Fact]
    public async Task RecordAsync_SameFeedListsStoryAgain_KeepsTheFirstSightingOnly()
    {
        await using var db = NewDb();
        var feed = Feed("A");

        Assert.Equal(1, await RecordAsync(db, feed, Now, Story("https://x.test/1")));
        Assert.Equal(0, await RecordAsync(db, feed, Now.AddMinutes(30), Story("https://x.test/1")));

        Assert.Single(db.Ideas);
        Assert.Equal(Now, Assert.Single(db.IdeaSightings).SeenAt);
    }

    // Counting who covered a story depends on the second feed's mention not being thrown away.
    [Fact]
    public async Task RecordAsync_AnotherFeedCarriesTheStory_AddsASightingNotAnIdea()
    {
        await using var db = NewDb();
        await RecordAsync(db, Feed("A"), Now, Story("https://x.test/1"));
        await RecordAsync(db, Feed("B"), Now.AddHours(5), Story("https://x.test/1?utm_source=b"));

        Assert.Equal("A", Assert.Single(db.Ideas).SourceName);
        var second = db.IdeaSightings.Single(s => s.ReporterName == "B");
        Assert.Equal(Now.AddHours(5), second.SeenAt);
        Assert.Equal("https://x.test/1?utm_source=b", second.Url);
    }

    [Fact]
    public async Task RecordAsync_TwoFeedsInOneUnsavedCycle_ShareOneIdea()
    {
        await using var db = NewDb();
        await StoryRecorder.RecordAsync(db, Feed("A"), [Story("https://x.test/1")], Now, CancellationToken.None);
        await StoryRecorder.RecordAsync(db, Feed("B"), [Story("https://x.test/1")], Now, CancellationToken.None);
        await db.SaveChangesAsync();

        Assert.Single(db.Ideas);
        Assert.Equal(2, db.IdeaSightings.Count());
    }

    [Fact]
    public async Task RecordAsync_StoryListedTwiceInOneFeed_IsOneIdeaAndOneSighting()
    {
        await using var db = NewDb();

        Assert.Equal(1, await RecordAsync(db, Feed("A"), Now, Story("https://x.test/1", "One"), Story("https://x.test/1", "Two")));
        Assert.Single(db.IdeaSightings);
    }

    [Fact]
    public async Task RecordAsync_OlderDataHoldsSeveralIdeasWithOneKey_SightsThePrimaryEveryTime()
    {
        await using var db = NewDb();
        var key = DeduplicationKeyGenerator.Generate("https://x.test/1", "T");
        Idea Existing(Guid? duplicateOf) => new()
        {
            Title = "T", SourceName = "Old", Url = "https://x.test/1", DeduplicationKey = key,
            DetectedAt = Now.AddDays(-9), DuplicateOfId = duplicateOf
        };
        var primary = Existing(null);
        primary.DetectedAt = Now.AddDays(-8);
        db.Ideas.AddRange(Existing(primary.Id), primary);
        await db.SaveChangesAsync();
        var feed = Feed("A");

        Assert.Equal(0, await RecordAsync(db, feed, Now, Story("https://x.test/1")));
        Assert.Equal(0, await RecordAsync(db, feed, Now, Story("https://x.test/1")));

        Assert.Equal(primary.Id, Assert.Single(db.IdeaSightings).IdeaId);
    }

    [Theory]
    [InlineData("https://www.Example.com/a?b=1", "example.com")]
    [InlineData("https://blog.example.com/a", "blog.example.com")]
    [InlineData("not a link", null)]
    [InlineData(null, null)]
    public void StoryOrigin_IsTheSiteTheLinkLeadsTo(string? url, string? expected) =>
        Assert.Equal(expected, StoryOrigin.FromUrl(url));
}
