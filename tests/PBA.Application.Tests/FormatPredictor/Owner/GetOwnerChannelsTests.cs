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
}
