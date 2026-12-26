using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// A label made before a title change no longer describes the title the owner would see, so the hand-check must
// know. The mark lives on the video, so it also covers labels written after the change and every labeller version.
public class VideoRowWriterTitleChangeTests
{
    private static readonly DateTimeOffset First = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = First.AddDays(3);

    private readonly InMemoryContextFactory _factory = new();

    private async Task<Guid> SeedVideoAsync(string? title)
    {
        await using var db = _factory.CreateDbContext();
        var video = new CohortVideo { VideoId = "FIXTURE_v1", CohortChannelId = Guid.NewGuid(), FirstSeenAt = First, Source = DataSource.Fixture };
        db.CohortVideos.Add(video);
        if (title is not null)
        {
            db.CohortVideoText.Add(new CohortVideoText { CohortVideoId = video.Id, Title = title, RefreshedAt = First, Source = DataSource.Fixture });
        }

        await db.SaveChangesAsync();
        return video.Id;
    }

    private async Task<CohortVideo> WriteAsync(Guid id, string title, DateTimeOffset at)
    {
        await using (var db = _factory.CreateDbContext())
        {
            var video = await db.CohortVideos.FindAsync(id);
            await VideoRowWriter.UpsertDetailsAsync(db, video!, new VideoDetails("FIXTURE_v1", title, false, "22"), at, DataSource.Fixture, default);
            await db.SaveChangesAsync();
        }

        await using var check = _factory.CreateDbContext();
        return (await check.CohortVideos.FindAsync(id))!;
    }

    [Fact]
    public async Task UpsertDetails_DifferentTitle_MarksTitleChanged()
    {
        var id = await SeedVideoAsync("Old title");

        var video = await WriteAsync(id, "New title", Later);

        Assert.Equal(Later, video.TitleChangedAt);
    }

    [Fact]
    public async Task UpsertDetails_SameTitle_LeavesMarkAlone()
    {
        var id = await SeedVideoAsync("Same title");

        var video = await WriteAsync(id, "Same title", Later);

        Assert.Null(video.TitleChangedAt);
    }

    // After the text was deleted (30-day rule) a change can't be ruled out, so re-creating the row marks it.
    [Fact]
    public async Task UpsertDetails_TextRowCreated_MarksTitleChanged()
    {
        var id = await SeedVideoAsync(title: null);

        var video = await WriteAsync(id, "Any title", Later);

        Assert.Equal(Later, video.TitleChangedAt);
    }
}
