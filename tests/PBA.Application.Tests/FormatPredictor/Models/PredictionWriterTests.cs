using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.Models.ModelTestData;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>Slice 7 plan 5.2: one prediction per version and test channel, from the right record, before the result is due.</summary>
public class PredictionWriterTests
{
    private static readonly LoadedFreeze Frozen = Freeze(FreezeRow(T0.AddDays(100), [F1], 50));

    [Fact]
    public void Due_UsesTheBRecordForModelB_AndTheARecordForTheRest()
    {
        var c = Channel(T0.AddDays(60), ChannelOutcome.StillRunning);

        var due = PredictionWriter.Due(Frozen, [c], new HashSet<(Guid, Guid)>(), T0.AddDays(100));

        Assert.Equal(4, due.Count);
        foreach (var p in due)
        {
            var kind = Frozen.Versions.Single(v => v.Row.Id == p.VersionId).Row.Kind;
            Assert.Equal(kind == FormatModelKind.B ? c.B!.Id : c.A!.Id, p.SnapshotId);
        }
    }

    [Theory]
    [InlineData(137.9, 4)]
    [InlineData(138, 0)] // enrolled day 60 + 78: the result is due, so no prediction can be saved
    public void Due_OnlyBeforeTheResultIsDue(double nowDay, int expected) =>
        Assert.Equal(expected, PredictionWriter.Due(Frozen, [Channel(T0.AddDays(60), ChannelOutcome.StillRunning)],
            new HashSet<(Guid, Guid)>(), T0.AddDays(nowDay)).Count);

    [Fact]
    public void Due_SkipsWhatIsSaved_AndChannelsWithoutTheRecord()
    {
        var c = Channel(T0.AddDays(60), ChannelOutcome.StillRunning);
        var noRecords = Channel(T0.AddDays(60), ChannelOutcome.StillRunning, snapshots: false);
        var saved = Frozen.Versions.Take(3).Select(v => (v.Row.Id, c.Id)).ToHashSet();

        var due = PredictionWriter.Due(Frozen, [c, noRecords], saved, T0.AddDays(100));

        Assert.Equal([Frozen.Versions[3].Row.Id], due.Select(p => p.VersionId));
    }
}
