using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Application.Tests.FormatPredictor.Results;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor.Owner;

// Slice 8 plan, section 7: the form says the 60 days start now, and each card shows the owner pass's last read of it.
public class GetOwnerChannelsTests
{
    [Fact]
    public async Task Get_EachCard_ShowsItsOwnLastRead_AndTheFormSaysTheWindowStartsNow()
    {
        using var w = new OwnerTestWorld();
        var format = ResultsSeed.AddFormat(w.Db, "story").Id;
        var read = ResultsSeed.Enrolled(w.Db, format, [], source: DataSource.OwnerFixture, age: 0);
        var unread = ResultsSeed.Enrolled(w.Db, format, [], source: DataSource.OwnerFixture, age: 0, tracked: false);
        await w.Db.SaveChangesAsync();
        var lastRead = Now.AddHours(-5);
        (await w.Db.CohortChannelTracking.SingleAsync(t => t.CohortChannelId == read.Id)).LastSuccessfulCheckAt = lastRead;
        await w.Db.SaveChangesAsync();

        var result = await new GetOwnerChannels.Handler(w.Db, w.Reader).Handle(new GetOwnerChannels.Query(), default);

        Assert.Equal(OwnerWording.WindowStartsNow, result.Value!.RegisterNote);
        var cards = result.Value.Channels.ToDictionary(c => c.Id);
        Assert.Equal(lastRead, cards[read.Id].LastReadAt);
        Assert.Null(cards[unread.Id].LastReadAt);
    }

    // Each card shows when its videos went out, as days since registration: YouTube's publish time once read, the
    // first sighting until then. A channel with none shows none, which is how "never posted" is seen coming.
    [Fact]
    public async Task Get_EachCard_ShowsTheDayEachVideoWentOut()
    {
        using var w = new OwnerTestWorld();
        var format = ResultsSeed.AddFormat(w.Db, "story").Id;
        var posted = ResultsSeed.Enrolled(w.Db, format, [new SeedVideo(null), new SeedVideo(null)], source: DataSource.OwnerFixture, age: 0);
        var silent = ResultsSeed.Enrolled(w.Db, format, [], source: DataSource.OwnerFixture, age: 0);
        await w.Db.SaveChangesAsync();
        var second = await w.Db.CohortVideos.OrderBy(v => v.FirstSeenAt).Skip(1).FirstAsync(v => v.CohortChannelId == posted.Id);
        w.Db.CohortVideoMetadata.Add(new() { CohortVideoId = second.Id, PublishedAt = posted.EnrolledAt!.Value.AddDays(5).AddHours(3),
            DurationSeconds = 600, RefreshedAt = Now, Source = DataSource.OwnerFixture });
        await w.Db.SaveChangesAsync();

        var cards = (await new GetOwnerChannels.Handler(w.Db, w.Reader).Handle(new GetOwnerChannels.Query(), default))
            .Value!.Channels.ToDictionary(c => c.Id);

        Assert.Equal([1, 5], cards[posted.Id].VideoDays);
        Assert.Empty(cards[silent.Id].VideoDays);
    }
}
