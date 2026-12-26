using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.LabellingTestData;
using static PBA.Infrastructure.Tests.FormatPredictor.RetentionTestData;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The slice 4 tables against real Postgres: retention clocks, and the constraints the in-memory provider ignores
// (unique and partial unique indexes, cascade, set-null and restrict).
public class LabellingPostgresTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly DateTimeOffset Expired30 = Now.AddDays(-29) - Minute;
    private static readonly DateTimeOffset Kept30 = Now.AddDays(-29) + Minute;

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateContext();
        await TruncateAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task SeedAsync(params object[] rows)
    {
        await using var db = fixture.CreateContext();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private async Task SweepAsync()
    {
        await using var db = fixture.CreateContext();
        await new RetentionSweeper(db, Options(), new TestClock(Now), NullLogger<RetentionSweeper>.Instance).SweepAsync(default);
    }

    // A young, confirmed parent, so no row under test is reached through a cascade.
    private async Task<(FormatDefinition Format, CohortVideo Video)> SeedLiveVideoAsync()
    {
        var format = Format(Now.AddDays(-100));
        var channel = Channel(format.Id, Now.AddDays(-2), CohortStatus.Enrolled, lastConfirmedAt: Now);
        channel.EnrolledAt = Now.AddDays(-2);
        var video = Video(channel, Now.AddDays(-2), lastConfirmedAt: Now);
        await SeedAsync(format, channel, video);
        return (format, video);
    }

    [Fact]
    public async Task Sweep_DeletesEachLabellingDerivedTable_OnItsOwnClock()
    {
        var (format, video) = await SeedLiveVideoAsync();
        var oldLabel = Label(video, Expired30, format.Id, version: "v1");
        var youngLabel = Label(video, Kept30, format.Id, version: "v2");
        var oldSample = Sample(Expired30, version: "v1", closedAt: Expired30);
        var youngSample = Sample(Kept30, version: "v2");
        await SeedAsync(oldLabel, youngLabel, oldSample, youngSample,
            Item(youngSample, 1, Expired30, video.Id), Item(youngSample, 2, Kept30, video.Id));

        await SweepAsync();

        await using var db = fixture.CreateContext();
        Assert.Equal([youngLabel.Id], await db.VideoLabels.Select(l => l.Id).ToListAsync());
        Assert.Equal([youngSample.Id], await db.LabelCheckSamples.Select(s => s.Id).ToListAsync());
        Assert.Equal([2], await db.LabelCheckItems.Select(i => i.Position).ToListAsync());
    }

    // The label is our tag, not YouTube text: the text clock must not take it.
    [Fact]
    public async Task Sweep_TextExpires_LabelSurvives()
    {
        var (format, video) = await SeedLiveVideoAsync();
        var label = Label(video, Kept30, format.Id);
        await SeedAsync(VideoText(video, Expired30), label);

        await SweepAsync();

        await using var db = fixture.CreateContext();
        Assert.False(await db.CohortVideoText.AnyAsync());
        Assert.True(await db.VideoLabels.AnyAsync(l => l.Id == label.Id));
    }

    // Spend records follow the Own clock; the version record holds the check gate and is never deleted.
    [Fact]
    public async Task Sweep_DeletesOldLabellingCalls_KeepsVersionRecords()
    {
        var oldCall = Call(Now.AddDays(-399) - Minute, Guid.NewGuid());
        var youngCall = Call(Now.AddDays(-399) + Minute, Guid.NewGuid());
        await SeedAsync(oldCall, youngCall, VersionRecord(Now.AddDays(-2000), [Guid.NewGuid()]));

        await SweepAsync();

        await using var db = fixture.CreateContext();
        Assert.Equal([youngCall.Id], await db.LabellingCalls.Select(c => c.Id).ToListAsync());
        Assert.Equal(1, await db.LabellerVersionRecords.CountAsync());
    }

    [Fact]
    public async Task VideoLabel_SecondRowForSameVideoAndVersion_IsRefused()
    {
        var (format, video) = await SeedLiveVideoAsync();
        await SeedAsync(Label(video, Now, format.Id));

        await Assert.ThrowsAsync<DbUpdateException>(() => SeedAsync(Label(video, Now, format.Id)));
        await SeedAsync(Label(video, Now, format.Id, version: "v2"));
    }

    [Fact]
    public async Task LabelCheckSample_SecondOpenSampleForSameVersion_IsRefused_ClosedOnesAllowed()
    {
        await SeedAsync(Sample(Now), Sample(Now, closedAt: Now), Sample(Now, closedAt: Now),
            Sample(Now, version: "v2"), Sample(Now, source: DataSource.YouTubeApi));

        await Assert.ThrowsAsync<DbUpdateException>(() => SeedAsync(Sample(Now)));
    }

    [Fact]
    public async Task DeletingVideo_CascadesLabels_AndLeavesItemsWithNoVideo()
    {
        var (format, video) = await SeedLiveVideoAsync();
        var sample = Sample(Now);
        await SeedAsync(Label(video, Now, format.Id), sample, Item(sample, 1, Now, video.Id, format.Id));

        await using (var db = fixture.CreateContext())
        {
            await db.CohortVideos.Where(v => v.Id == video.Id).ExecuteDeleteAsync();
        }

        await using var check = fixture.CreateContext();
        Assert.False(await check.VideoLabels.AnyAsync());
        var item = await check.LabelCheckItems.SingleAsync();
        Assert.Null(item.CohortVideoId);
        Assert.Equal(format.Id, item.LlmFormatDefinitionId);
    }

    [Fact]
    public async Task DeletingSample_CascadesItems()
    {
        var sample = Sample(Now);
        await SeedAsync(sample, Item(sample, 1, Now), Item(sample, 2, Now));

        await using (var db = fixture.CreateContext())
        {
            await db.LabelCheckSamples.ExecuteDeleteAsync();
        }

        await using var check = fixture.CreateContext();
        Assert.False(await check.LabelCheckItems.AnyAsync());
    }

    [Fact]
    public async Task DeletingFormat_NamedByLabelOrItem_IsRefused()
    {
        var (format, video) = await SeedLiveVideoAsync();
        var spare = Format(Now);
        var sample = Sample(Now);
        await SeedAsync(spare, Label(video, Now, format.Id), sample, Item(sample, 1, Now, llmFormatId: spare.Id));

        await using var db = fixture.CreateContext();
        await Assert.ThrowsAnyAsync<Exception>(() => db.FormatDefinitions.Where(f => f.Id == format.Id).ExecuteDeleteAsync());
        await Assert.ThrowsAnyAsync<Exception>(() => db.FormatDefinitions.Where(f => f.Id == spare.Id).ExecuteDeleteAsync());
    }
}
