using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// When BatchGetStats is short, the calls must go to readings whose window is closing; uploads checks go to the
// channels with the least coverage; details go to the videos that have waited longest.
public class TrackingPlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 19, 0, 0, TimeSpan.Zero);

    private static StatsCandidate Stats(string videoId, double earlyInDays, double settleInDays, bool hasEarlyRow = false) =>
        new(Guid.NewGuid(), videoId, Now.AddDays(earlyInDays), Now.AddDays(settleInDays), hasEarlyRow);

    [Fact]
    public void OrderStats_UrgentByOpenDeadline_ThenOthersOldestFirst()
    {
        var day7Due = Stats("v7", earlyInDays: 1.5, settleInDays: 8.5);
        var day14Due = Stats("v14", earlyInDays: -6, settleInDays: 1, hasEarlyRow: true);
        var laterOld = Stats("vOld", earlyInDays: 4, settleInDays: 11);
        var laterNew = Stats("vNew", earlyInDays: 6, settleInDays: 13);

        var ordered = TrackingPlanner.OrderStats([laterNew, day7Due, laterOld, day14Due], 2, Now);

        Assert.Equal(["v14", "v7", "vOld", "vNew"], ordered.Select(c => c.VideoId));
    }

    [Fact]
    public void OrderStats_Day7RowPresent_UsesSettleBy()
    {
        // Its EarlySettleBy has passed, but with the day-7 row written only SettleBy is open, and that is far off.
        var settled7 = Stats("vSettled", earlyInDays: -1, settleInDays: 6, hasEarlyRow: true);
        var open7 = Stats("vOpen", earlyInDays: 1, settleInDays: 8);

        var ordered = TrackingPlanner.OrderStats([settled7, open7], 2, Now);

        Assert.Equal(["vOpen", "vSettled"], ordered.Select(c => c.VideoId));
    }

    [Fact]
    public void OrderStats_Day7DeadlinePassedWithoutRow_UsesSettleBy()
    {
        // The day-7 deadline lapsed before its row was written, so no reading can help it now; the day-14
        // deadline hours away is the one a starved bucket must serve first.
        var lapsed7 = Stats("vLapsed", earlyInDays: -1, settleInDays: 6);
        var day14Soon = Stats("v14", earlyInDays: -6, settleInDays: 0.25, hasEarlyRow: true);

        var ordered = TrackingPlanner.OrderStats([lapsed7, day14Soon], 2, Now);

        Assert.Equal(["v14", "vLapsed"], ordered.Select(c => c.VideoId));
    }

    [Fact]
    public void OrderStats_Ties_VideoIdOrdinal()
    {
        var ordered = TrackingPlanner.OrderStats(
            [Stats("vb", 1, 8), Stats("vB", 1, 8), Stats("va", 1, 8), Stats("y", 5, 12), Stats("x", 5, 12)], 2, Now);

        Assert.Equal(["vB", "va", "vb", "x", "y"], ordered.Select(c => c.VideoId));
    }

    [Fact]
    public void OrderUploadsChecks_NeverSucceededFirst_ThenOldestSuccess_ThenChannelId()
    {
        var ordered = TrackingPlanner.OrderUploadsChecks(
        [
            new UploadsCandidate(Guid.NewGuid(), "c-recent", Now.AddDays(-1)),
            new UploadsCandidate(Guid.NewGuid(), "b-never", null),
            new UploadsCandidate(Guid.NewGuid(), "c-old", Now.AddDays(-3)),
            new UploadsCandidate(Guid.NewGuid(), "a-never", null),
            new UploadsCandidate(Guid.NewGuid(), "b-old", Now.AddDays(-3)),
        ]);

        Assert.Equal(["a-never", "b-never", "b-old", "c-old", "c-recent"], ordered.Select(c => c.ChannelId));
    }

    [Fact]
    public void OrderDetails_OldestFirstSeenFirst()
    {
        var ordered = TrackingPlanner.OrderDetails(
        [
            new DetailsCandidate(Guid.NewGuid(), "v3", Now),
            new DetailsCandidate(Guid.NewGuid(), "v2", Now.AddDays(-2)),
            new DetailsCandidate(Guid.NewGuid(), "v1", Now.AddDays(-2)),
        ]);

        Assert.Equal(["v1", "v2", "v3"], ordered.Select(c => c.VideoId));
    }
}
