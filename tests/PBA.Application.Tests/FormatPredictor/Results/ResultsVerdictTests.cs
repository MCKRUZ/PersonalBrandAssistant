using PBA.Application.Features.FormatPredictor.Results;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;
using static PBA.Application.Tests.FormatPredictor.Results.GetFormatPredictorResultsHandlerTests;
using static PBA.Application.Tests.FormatPredictor.Results.ResultsSeed;

namespace PBA.Application.Tests.FormatPredictor.Results;

// The spec: "If the evidence says no format is a good bet, report that. Do not produce a winner because I asked
// for one." Each verdict is reached on data built to deserve it, and a winner is never named off the headline view.
public class ResultsVerdictTests
{
    private static (FormatDefinition A, FormatDefinition B, FormatDefinition C) Seed(ApplicationDbContext db, int a, int b, int c, int n = 40)
    {
        var fa = AddFormat(db, "a");
        var fb = AddFormat(db, "b");
        var fc = AddFormat(db, "c");
        Channels(db, fa.Id, a, n);
        Channels(db, fb.Id, b, n);
        Channels(db, fc.Id, c, n);
        return (fa, fb, fc);
    }

    [Fact]
    public async Task Handle_ClearWinner_Named_WithFailuresToLoseName()
    {
        using var db = CreateContext();
        var (a, _, _) = Seed(db, 30, 3, 3);

        var dto = await ValueAsync(db, Settings());

        Assert.Equal((VerdictKinds.Named, a.Id, (NoBestFormatReason?)null), (dto.Verdict.Kind, dto.Verdict.BestFormatId, dto.Verdict.Reason));
        Assert.StartsWith("A has the best odds", dto.Verdict.Sentence);
        Assert.True(dto.Spread.Detected);
        Assert.Equal("a", dto.Formats[0].Key);
        Assert.NotNull(dto.ChangeOurMinds.FailuresToLoseName);
        Assert.Null(dto.ChangeOurMinds.ChannelsToCompareTwo);
    }

    [Fact]
    public async Task Handle_EqualFormats_CannotTell_WithCompareTwoCount()
    {
        using var db = CreateContext();
        Seed(db, 10, 10, 10);

        var dto = await ValueAsync(db, Settings());

        Assert.Equal(VerdictKinds.CannotTell, dto.Verdict.Kind);
        Assert.Null(dto.Verdict.BestFormatId);
        Assert.Equal("The data can't tell the formats apart yet.", dto.Verdict.Sentence);
        Assert.NotNull(dto.ChangeOurMinds.ChannelsToCompareTwo);
        Assert.Null(dto.ChangeOurMinds.FailuresToLoseName);
    }

    // Q22: every upper bound under 10% says "no good bet" whatever the ranking.
    [Fact]
    public async Task Handle_EveryFormatLow_NoGoodBet()
    {
        using var db = CreateContext();
        Seed(db, 0, 1, 0, n: 60);

        var dto = await ValueAsync(db, Settings());

        Assert.Equal((VerdictKinds.NoGoodBet, true), (dto.Verdict.Kind, dto.Verdict.NoGoodBet));
        Assert.All(dto.Formats, r => Assert.True(r.Rates.Headline.High < 0.10));
        Assert.StartsWith("No format is a good bet", dto.Verdict.Sentence);
    }

    // At 1,000 views every channel succeeds; even so, only the headline view can name a format.
    [Fact]
    public async Task Handle_OtherLevel_NeverNames()
    {
        using var db = CreateContext();
        Seed(db, 30, 3, 3);

        var dto = await ValueAsync(db, Settings(), level: 1_000);

        Assert.Equal((false, VerdictKinds.CannotTell, NoBestFormatReason.NotHeadlineView, false),
            (dto.IsHeadlineView, dto.Verdict.Kind, dto.Verdict.Reason, dto.Verdict.NoGoodBet));
        Assert.Contains("headline view", dto.Verdict.Sentence);
    }

    // The default epoch has the most resolved channels; a winner in another epoch is shown but not named.
    [Fact]
    public async Task Handle_Epochs_DefaultHasMostResolved_OtherEpochNeverNames()
    {
        using var db = CreateContext();
        var (a, b, c) = Seed(db, 30, 3, 3);
        var later = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        foreach (var f in new[] { a, b, c })
        {
            for (var i = 0; i < 50; i++)
            {
                Enrolled(db, f.Id, [new SeedVideo(i < 5)], enrolledAt: later);
            }
        }

        var s = Settings() with { Now = new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero) };
        var byDefault = await ValueAsync(db, s);
        var older = await ValueAsync(db, s, epoch: new DateOnly(2025, 3, 31));

        Assert.Equal(new DateOnly(2026, 11, 16), byDefault.Epoch);
        Assert.Equal(150, byDefault.Epochs.Single(e => e.IsDefault).Resolved);
        Assert.Equal(120, byDefault.Epochs.Single(e => e.StartedOn == new DateOnly(2025, 3, 31)).Resolved);
        Assert.Equal(150, byDefault.B0.Headline.N);
        Assert.Equal((120, NoBestFormatReason.NotDefaultEpoch), (older.B0.Headline.N, older.Verdict.Reason));
    }

    [Fact]
    public async Task Handle_LabelledView_FixtureShown_LiveWithheldUnlessCheckPassed()
    {
        using var db = CreateContext();
        var a = AddFormat(db, "a");
        var b = AddFormat(db, "b");
        var fixtureChannel = Enrolled(db, a.Id, [new SeedVideo(true), new SeedVideo(true), new SeedVideo(false)]);
        var liveChannel = Enrolled(db, a.Id, [new SeedVideo(true), new SeedVideo(true), new SeedVideo(true)], source: DataSource.YouTubeApi);
        Label(db, fixtureChannel, b.Id, DataSource.Fixture, LabelCheckGate.NotOnRealData);
        Label(db, liveChannel, a.Id, DataSource.YouTubeApi, LabelCheckGate.Failed);

        var fixture = (await ValueAsync(db, Settings())).Labelled;
        var live = (await ValueAsync(db, Settings(source: FormatPredictorSource.YouTubeApi))).Labelled;

        Assert.True(fixture.Shown);
        var row = fixture.Agreement.Single(r => r.Key == "a");
        Assert.Equal((0, 1, 0.0), (row.Same, row.Other, row.Agreement!.Value));
        Assert.Equal(1, fixture.Rows.Single(r => r.Key == "b").Headline.N);
        Assert.False(live.Shown);
        Assert.Contains("hasn't passed", live.WithheldReason);
        Assert.Empty(live.Rows);
    }

    private static void Label(ApplicationDbContext db, CohortChannel channel, Guid format, DataSource source, LabelCheckGate gate)
    {
        db.LabellerVersionRecords.Add(new LabellerVersionRecord
        {
            Source = source, LabellerVersion = "v1", CreatedAt = Now, PromptHash = "h", FormatIds = [format], CheckGate = gate,
        });
        foreach (var video in db.CohortVideos.Local.Where(v => v.CohortChannelId == channel.Id).ToList())
        {
            db.VideoLabels.Add(new VideoLabel
            {
                CohortVideoId = video.Id, LabellerVersion = "v1", RequestedModel = "m", PromptHash = "h", FirstAttemptAt = Now,
                LabelledAt = Now, FormatDefinitionId = format, Source = source,
            });
        }
    }
}
