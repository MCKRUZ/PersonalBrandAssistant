using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Publishing;
using PBA.Infrastructure.Tests.Data;
using Xunit;

namespace PBA.Infrastructure.Tests.Publishing;

/// <summary>
/// What uses up a YouTube upload day. Each case pins the exact count, because counting an upload twice
/// is as wrong as missing it: it refuses a clip that had room.
/// </summary>
public sealed class YouTubeUploadPacerCountTests : IDisposable
{
    // 10:00 UTC = 02:00 Pacific, two hours into the quota day.
    internal static readonly DateTimeOffset Now = new(2026, 8, 10, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Yesterday = Now.AddHours(-3);
    private static readonly DateTimeOffset NextWeek = Now.AddDays(7);

    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(PublishStatus.Published)]
    [InlineData(PublishStatus.Failed)]
    public async Task AnUploadMadeDuringTheRequest_Counts(PublishStatus outcome)
    {
        Add(_db, Clip(ContentStatus.Approved), outcome, Now.AddHours(-1));

        await AssertUsedTodayAsync(1);
    }

    [Theory]
    [InlineData(ContentStatus.Published, PublishStatus.Published)]
    [InlineData(ContentStatus.Scheduled, PublishStatus.Failed)]
    public async Task AHeldClipThatWasUploaded_CountsOnce(ContentStatus status, PublishStatus outcome)
    {
        Add(_db, Clip(status, handoverAt: Now.AddHours(-2)), outcome, Now.AddHours(-1));

        await AssertUsedTodayAsync(1);
    }

    // It cost an upload today and will cost another on its new day.
    [Fact]
    public async Task AClipThatFailedAndWasRescheduled_CountsOnBothDays()
    {
        Add(_db, Clip(ContentStatus.Scheduled, handoverAt: Now.AddDays(1)), PublishStatus.Failed, Now.AddHours(-1));

        await AssertUsedTodayAsync(1);
        Assert.Equal(new DateTimeOffset(2026, 8, 12, 8, 0, 0, TimeSpan.Zero), await NextSlotAsync(_db, budget: 1));
    }

    // The record is shared, and its first platform is TikTok.
    [Fact]
    public async Task AClipWithYouTubeAsItsSecondPlatform_Counts()
    {
        var clip = Clip(ContentStatus.Published, platforms: [Platform.TikTok, Platform.YouTube]);
        Add(_db, clip, PublishStatus.Published, Now.AddHours(-1), Platform.TikTok);
        Add(_db, clip, PublishStatus.Published, Now.AddHours(-1), Platform.YouTube);

        await AssertUsedTodayAsync(1);
    }

    // Deleting the clip does not give the upload back.
    [Fact]
    public async Task AnUploadedClipDeletedSince_StillCounts()
    {
        var clip = Clip(ContentStatus.Published);
        clip.IsDeleted = true;
        Add(_db, clip, PublishStatus.Published, Now.AddHours(-1));

        await AssertUsedTodayAsync(1);
    }

    [Fact]
    public async Task YesterdaysUpload_DoesNotCount()
    {
        Add(_db, Clip(ContentStatus.Published, createdAt: Yesterday), PublishStatus.Published, Yesterday);

        await AssertUsedTodayAsync(0);
    }

    // A retry stamps the same record with the time it was tried, so it moves to the day it was retried on.
    [Fact]
    public async Task YesterdaysFailureRetriedToday_Counts()
    {
        Add(_db, Clip(ContentStatus.Approved, createdAt: Yesterday), PublishStatus.Published, Now.AddHours(-1));

        await AssertUsedTodayAsync(1);
    }

    [Fact]
    public async Task AnotherPlatformsUpload_DoesNotCount()
    {
        Add(_db, Clip(ContentStatus.Published, platforms: [Platform.TikTok]),
            PublishStatus.Published, Now.AddHours(-1), Platform.TikTok);

        await AssertUsedTodayAsync(0);
    }

    [Fact]
    public async Task AnUploadStillRunning_Counts()
    {
        _db.Contents.Add(Clip(ContentStatus.Approved));
        _db.Contents.Add(Clip(ContentStatus.Approved, platforms: [Platform.TikTok, Platform.YouTube]));
        _db.Contents.Add(Clip(ContentStatus.Approved, platforms: [Platform.TikTok]));

        await AssertUsedTodayAsync(2);
    }

    // The first platform failed, so the clip never reached YouTube.
    [Fact]
    public async Task AClipThatStoppedBeforeYouTube_DoesNotCount()
    {
        Add(_db, Clip(ContentStatus.Approved, platforms: [Platform.TikTok, Platform.YouTube]),
            PublishStatus.Failed, Now.AddHours(-1), Platform.TikTok);

        await AssertUsedTodayAsync(0);
    }

    [Fact]
    public async Task AnOverdueBookingNotYetSent_CountsAsTodays()
    {
        _db.Contents.Add(Clip(ContentStatus.Scheduled, handoverAt: Yesterday, createdAt: Yesterday));

        await AssertUsedTodayAsync(1);
    }

    // Somebody published it by hand before its turn, so the day it was booked onto is free again.
    [Fact]
    public async Task AClipPublishedBeforeItsHandover_FreesTheDayItWasBookedOnto()
    {
        Add(_db, Clip(ContentStatus.Published, handoverAt: Now.AddDays(1)), PublishStatus.Published, Now.AddHours(-1));
        await _db.SaveChangesAsync();

        Assert.Equal(new DateTimeOffset(2026, 8, 11, 8, 0, 0, TimeSpan.Zero), await NextSlotAsync(_db, budget: 1));
    }

    private async Task AssertUsedTodayAsync(int expected)
    {
        await _db.SaveChangesAsync();
        await AssertUsedTodayAsync(_db, expected);
    }

    /// <summary>Exact, from both sides: one more in the budget leaves room today, and one fewer does not.</summary>
    internal static async Task AssertUsedTodayAsync(ApplicationDbContext db, int expected)
    {
        Assert.Equal(Now, await NextSlotAsync(db, expected + 1));

        if (expected > 0)
            Assert.NotEqual(Now, await NextSlotAsync(db, expected));
    }

    internal static Task<DateTimeOffset?> NextSlotAsync(ApplicationDbContext db, int budget)
    {
        var options = new Mock<IOptionsMonitor<YouTubePublishingOptions>>();
        options.Setup(o => o.CurrentValue).Returns(new YouTubePublishingOptions { DailyUploadBudget = budget });

        return new YouTubeUploadPacer(db, options.Object, new FixedClock(Now))
            .NextHandoverSlotAsync(NextWeek, CancellationToken.None);
    }

    internal static Content Clip(ContentStatus status, DateTimeOffset? handoverAt = null,
        DateTimeOffset? createdAt = null, Platform[]? platforms = null) => new()
    {
        Title = "clip",
        Body = "x",
        ContentType = ContentType.SocialClip,
        PrimaryPlatform = platforms?[0] ?? Platform.YouTube,
        TargetPlatforms = [.. platforms ?? [Platform.YouTube]],
        Status = status,
        HandoverAt = handoverAt,
        CreatedAt = createdAt ?? Now.AddHours(-1)
    };

    internal static void Add(ApplicationDbContext db, Content clip, PublishStatus outcome,
        DateTimeOffset triedAt, Platform platform = Platform.YouTube)
    {
        if (db.Entry(clip).State == EntityState.Detached)
            db.Contents.Add(clip);

        db.ContentPlatformPublishes.Add(new ContentPlatformPublish
        {
            ContentId = clip.Id,
            Platform = platform,
            Status = outcome,
            PublishedAt = triedAt
        });
    }
}

/// <summary>
/// The same count on Postgres. The in-memory provider runs any query it is given, so only this shows
/// that these ones translate to SQL. Requires Docker, as the other database tests here do.
/// </summary>
public sealed class YouTubeUploadPacerPostgresTests(ChannelAnalyticsDbFixture fixture)
    : IClassFixture<ChannelAnalyticsDbFixture>
{
    [Fact]
    public async Task EachKindOfUpload_CountsOnce()
    {
        await using var db = fixture.CreateContext();
        var now = YouTubeUploadPacerCountTests.Now;

        YouTubeUploadPacerCountTests.Add(db, YouTubeUploadPacerCountTests.Clip(ContentStatus.Approved),
            PublishStatus.Failed, now.AddHours(-1));
        YouTubeUploadPacerCountTests.Add(db,
            YouTubeUploadPacerCountTests.Clip(ContentStatus.Scheduled, handoverAt: now.AddHours(-2)),
            PublishStatus.Failed, now.AddHours(-1));
        db.Contents.Add(YouTubeUploadPacerCountTests.Clip(ContentStatus.Scheduled, handoverAt: now.AddHours(1)));
        db.Contents.Add(YouTubeUploadPacerCountTests.Clip(
            ContentStatus.Approved, platforms: [Platform.TikTok, Platform.YouTube]));
        db.Contents.Add(YouTubeUploadPacerCountTests.Clip(ContentStatus.Approved, platforms: [Platform.TikTok]));
        await db.SaveChangesAsync();

        await YouTubeUploadPacerCountTests.AssertUsedTodayAsync(db, 4);
    }
}
