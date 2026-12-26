using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.Models.ModelTestData;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>Slice 7 plan 5.3: the close, the scoring moment and test membership, all fixed by the freeze and enrolment times.</summary>
public class TestSetTests
{
    private static readonly DateTimeOffset T = T0.AddDays(100);

    private static ModelChannel At(double day, Guid format) => Channel(T0.AddDays(day), ChannelOutcome.StillRunning, format);

    [Fact]
    public void Window_EveryFormatFull_ClosesAtTheLastNthEnrolment_AndScores85DaysLater()
    {
        var channels = new[] { At(90, F1), At(95, F1), At(110, F2), At(130, F2), At(200, F1) };

        var w = TestSet.Window(FreezeRow(T, [F1, F2], 2), Settings(), channels);

        Assert.Equal((T0.AddDays(130), TestCloseReason.SlotsFull, T0.AddDays(130 + 78 + 7)), (w.CloseAt, w.Reason, w.ScoreAt));
    }

    [Fact]
    public void Window_OneFormatShort_ClosesAtCloseBy()
    {
        var w = TestSet.Window(FreezeRow(T, [F1, F2], 2), Settings(), [At(90, F1), At(95, F1), At(110, F2)]);

        Assert.Equal((T.AddDays(280), TestCloseReason.CloseByReached), (w.CloseAt, w.Reason));
    }

    [Fact]
    public void Window_FormatsFullBeforeTheFreeze_ClosesBeforeIt()
    {
        var channels = new[] { At(10, F1), At(50, F2) }; // day 10 is due on day 88, before T

        var w = TestSet.Window(FreezeRow(T, [F1, F2], 1), Settings(), channels);

        Assert.Equal(T0.AddDays(50), w.CloseAt);
        Assert.Equal([channels[1].Id], TestSet.Members(FreezeRow(T, [F1, F2], 1), Settings(), channels, w).Select(m => m.Id));
    }

    [Fact]
    public void Members_FirstNOfEachFrozenFormat_RankedOverEveryEnrolment_DueAfterTheFreeze()
    {
        var training = At(10, F1);   // due day 88, before T: takes a slot but is not tested
        var tested = At(30, F1);     // due day 108
        var overCap = At(40, F1);    // third in F1, beyond the 2 slots
        var unfrozen = At(35, Guid.NewGuid());
        var lateF2 = At(500, F2);    // after the close
        var freeze = FreezeRow(T, [F1, F2], 2);
        var all = new[] { training, tested, overCap, unfrozen, lateF2 };

        var members = TestSet.Members(freeze, Settings(), all, TestSet.Window(freeze, Settings(), all));

        Assert.Equal([tested.Id], members.Select(m => m.Id));
    }
}
