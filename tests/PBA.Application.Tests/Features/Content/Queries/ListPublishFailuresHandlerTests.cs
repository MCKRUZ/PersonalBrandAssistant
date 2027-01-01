using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.Content.Dtos;
using PBA.Application.Features.Content.Queries;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using Xunit;
using ContentEntity = PBA.Domain.Entities.Content;

namespace PBA.Application.Tests.Features.Content.Queries;

public sealed class ListPublishFailuresHandlerTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    private readonly FakePublishActivity _activity = new();

    private ContentEntity SeedClip(ContentStatus status = ContentStatus.Scheduled, double slotInHours = -1)
    {
        var clip = new ContentEntity
        {
            Title = "Clip",
            ContentType = ContentType.SocialClip,
            PrimaryPlatform = Platform.TikTok,
            Status = status,
            ScheduledAt = Now.AddHours(slotInHours)
        };
        _db.Contents.Add(clip);
        return clip;
    }

    private void SeedAttempt(ContentEntity clip, PublishStatus status, double hoursAgo,
        Platform platform = Platform.TikTok, string? error = null) =>
        _db.ContentPlatformPublishes.Add(new ContentPlatformPublish
        {
            ContentId = clip.Id,
            Platform = platform,
            Status = status,
            ErrorMessage = error,
            PublishedAt = Now.AddHours(-hoursAgo)
        });

    private async Task<IReadOnlyList<PublishFailureDto>> List()
    {
        await _db.SaveChangesAsync();
        var result = await new ListPublishFailures.Handler(_db, _activity)
            .Handle(new ListPublishFailures.Query(), CancellationToken.None);
        return result.Value!;
    }

    // Held clips stay Scheduled when they fail, an immediate post stays Approved, and a post whose second
    // platform failed is already Published. All three are failures someone has to see.
    [Theory]
    [InlineData(ContentStatus.Scheduled)]
    [InlineData(ContentStatus.Approved)]
    [InlineData(ContentStatus.Published)]
    public async Task FailedPost_IsListedWhateverStateTheContentIsIn(ContentStatus status)
    {
        var clip = SeedClip(status);
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1, error: "TikTok said no");

        var failure = Assert.Single(await List());

        Assert.Equal(clip.Id, failure.ContentId);
        Assert.Equal(Platform.TikTok, failure.Publish.Platform);
        Assert.Equal("TikTok said no", failure.Publish.ErrorMessage);
    }

    [Fact]
    public async Task PostThatWentOutOnALaterAttempt_IsNotListed()
    {
        var clip = SeedClip(ContentStatus.Published);
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1);
        SeedAttempt(clip, PublishStatus.Published, hoursAgo: 2);

        Assert.Empty(await List());
    }

    [Fact]
    public async Task TwoFailedAttempts_AreOneRowWithTheLatestReason()
    {
        var clip = SeedClip();
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1, error: "latest");
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 48, error: "older");

        Assert.Equal("latest", Assert.Single(await List()).Publish.ErrorMessage);
    }

    [Fact]
    public async Task OnlyTheFailedPlatform_IsListed()
    {
        var clip = SeedClip(ContentStatus.Published);
        SeedAttempt(clip, PublishStatus.Published, hoursAgo: 1);
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1, platform: Platform.LinkedIn);

        Assert.Equal(Platform.LinkedIn, Assert.Single(await List()).Publish.Platform);
    }

    [Fact]
    public async Task RescheduledPost_IsNotListedUntilItsNewSlot()
    {
        SeedAttempt(SeedClip(slotInHours: 24), PublishStatus.Failed, hoursAgo: 1);

        Assert.Empty(await List());
    }

    // YouTube takes a clip days before it goes public. A failed hand-over needs someone now, while the
    // public slot is still ahead.
    [Fact]
    public async Task HandoverThatFailedBeforeThePublicSlot_IsListed()
    {
        var clip = SeedClip(slotInHours: 72);
        clip.HandoverAt = Now.AddHours(-1);
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1);

        Assert.Single(await List());
    }

    // Unpublishing or restoring a post sends it back to Draft, and a Retry there would post the draft.
    [Theory]
    [InlineData(ContentStatus.Idea)]
    [InlineData(ContentStatus.Draft)]
    [InlineData(ContentStatus.Review)]
    [InlineData(ContentStatus.Archived)]
    public async Task PostThatIsNotApproved_IsNotListed(ContentStatus status)
    {
        SeedAttempt(SeedClip(status), PublishStatus.Failed, hoursAgo: 1);

        Assert.Empty(await List());
    }

    [Fact]
    public async Task FailureBeingPostedAgain_SaysSo()
    {
        var clip = SeedClip(ContentStatus.Published);
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1);
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1, platform: Platform.LinkedIn);
        _activity.InFlight.Add((clip.Id, Platform.TikTok));

        var failures = await List();

        Assert.True(failures.Single(f => f.Publish.Platform == Platform.TikTok).Publish.IsPosting);
        Assert.False(failures.Single(f => f.Publish.Platform == Platform.LinkedIn).Publish.IsPosting);
    }

    // A platform's first attempt has no record until it ends, so the post as a whole has to say it.
    [Fact]
    public async Task PublishStatus_SaysAPlatformIsBeingPosted_EvenWithoutARecord()
    {
        var clip = SeedClip(ContentStatus.Published);
        SeedAttempt(clip, PublishStatus.Published, hoursAgo: 1);
        _activity.InFlight.Add((clip.Id, Platform.LinkedIn));

        var status = await StatusOf(clip);

        Assert.True(status.IsPosting);
        Assert.False(Assert.Single(status.Platforms).IsPosting);
    }

    [Fact]
    public async Task PublishStatus_IgnoresOtherPostsBeingSent()
    {
        var clip = SeedClip();
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1);
        _activity.InFlight.Add((Guid.NewGuid(), Platform.TikTok));

        var status = await StatusOf(clip);

        Assert.False(status.IsPosting);
        Assert.False(Assert.Single(status.Platforms).IsPosting);
    }

    private async Task<PublishStatusDto> StatusOf(ContentEntity clip)
    {
        await _db.SaveChangesAsync();
        var result = await new GetPublishStatus.Handler(_db, _activity)
            .Handle(new GetPublishStatus.Query(clip.Id), CancellationToken.None);
        return result.Value!;
    }

    [Fact]
    public async Task PublishStatus_ShowsOneRowPerPlatform_AndPublishedWins()
    {
        var clip = SeedClip(ContentStatus.Published);
        SeedAttempt(clip, PublishStatus.Published, hoursAgo: 2);
        SeedAttempt(clip, PublishStatus.Failed, hoursAgo: 1);

        Assert.Equal(PublishStatus.Published, Assert.Single((await StatusOf(clip)).Platforms).PublishStatus);
    }

    public void Dispose() => _db.Dispose();
}
