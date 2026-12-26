using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.Models.ModelTestData;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>Slice 7 plan 5.3 and 5.4: which test channels are scored, and how each one left out is counted.</summary>
public class FreezeScorerTests
{
    private static readonly DateTimeOffset T = T0.AddDays(100);

    private static Dictionary<(Guid, Guid), double> Predict(LoadedFreeze freeze, IEnumerable<ModelChannel> channels) =>
        (from c in channels from v in freeze.Versions select ((v.Row.Id, c.Id), 0.3)).ToDictionary(x => x.Item1, x => x.Item2);

    [Fact]
    public void Score_SortsEveryTestChannelIntoOneCount()
    {
        var epoch = new DateOnly(2026, 1, 1);
        var freeze = Freeze(FreezeRow(T, [F1], 50, epoch));
        ModelChannel C(ChannelOutcome o, DateOnly? e = null) => Channel(T0.AddDays(50), o, epoch: e ?? epoch);
        var scored = new[] { C(ChannelOutcome.Success), C(ChannelOutcome.Failure) };
        var missing = new[] { C(ChannelOutcome.Missing), C(ChannelOutcome.Overdue), C(ChannelOutcome.StillRunning) };
        var other = new[] { C(ChannelOutcome.PoorlyWatched), C(ChannelOutcome.CrossedViewCountChange),
            C(ChannelOutcome.Success, new DateOnly(2026, 6, 1)) };
        var noPrediction = C(ChannelOutcome.Success);
        var members = scored.Concat(missing).Concat(other).Append(noPrediction).ToList();

        var draft = FreezeScorer.Score(freeze, members, Predict(freeze, members.Take(members.Count - 1)));

        var n = draft.Figures.Counts;
        Assert.Equal((9, 2, 3, 1, 1, 1, 1), (n.TestChannels, n.Scored, n.MissingResult, n.PoorlyWatched, n.CrossedChange, n.LaterEpoch,
            n.MissingPrediction));
        var level = Assert.Single(draft.Figures.Levels);
        Assert.Equal((2, 5), (level.Channels, level.WorstCaseChannels)); // missing results fail in the worst case
    }

    [Fact]
    public void Score_BelowTheMinimum_IsNotEnoughData_AndTheFiguresStillSave()
    {
        var freeze = Freeze(FreezeRow(T, [F1], 50)) with { Settings = Settings(ModelSettings(minScored: 400)) };
        var members = new[] { Channel(T0.AddDays(50), ChannelOutcome.Success) };

        var draft = FreezeScorer.Score(freeze, members, Predict(freeze, members));

        Assert.Equal((ModelVerdictKind.NotEnoughData, ModelVerdictKind.NotEnoughData), (draft.Decision.ModelA, draft.Decision.ModelB));
        // One channel, two empty splits: the stored JSON must still be valid (no NaN).
        var back = ModelJson.Read<VerdictFigures>(ModelJson.Write(draft.Figures));
        Assert.Equal(1, back.Counts.Scored);
    }

    // Every slot can fill while gate 2 still holds the freeze, leaving no test channel at all; the score must still be
    // written as "not enough data" rather than throw on every pass and leave the page on "Frozen".
    [Fact]
    public void Score_WithNoScoredChannel_IsNotEnoughData()
    {
        var freeze = Freeze(FreezeRow(T, [F1], 50)) with { Settings = Settings(ModelSettings(minScored: 400)) };

        var draft = FreezeScorer.Score(freeze, [], Predict(freeze, []));

        Assert.Equal((ModelVerdictKind.NotEnoughData, ModelVerdictKind.NotEnoughData), (draft.Decision.ModelA, draft.Decision.ModelB));
        Assert.Equal(0, ModelJson.Read<VerdictFigures>(ModelJson.Write(draft.Figures)).Counts.Scored);
    }

    [Fact]
    public void Score_CountsLabelsFromVersionsTheFreezeDidNotAccept()
    {
        var freeze = Freeze(FreezeRow(T, [F1], 50), new HashSet<string> { "v1" });
        var members = new[]
        {
            Channel(T0.AddDays(50), ChannelOutcome.Success, features: Record(F1, 3, Video(version: "v1"), Video(version: "v2"))),
        };

        Assert.Equal(1, FreezeScorer.Score(freeze, members, Predict(freeze, members)).Figures.Counts.LabelsLeftOut);
    }
}
