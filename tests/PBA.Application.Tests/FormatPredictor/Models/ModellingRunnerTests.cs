using Microsoft.EntityFrameworkCore;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Tests.FormatPredictor.Results;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Models;

// The pure core is proven by the planted worlds; this walks the database side once, in order: feature records, the
// freeze, predictions, the one-time score and the owner's screen. It runs on the in-memory provider, so it proves the
// steps fit together, not that Postgres translates every query (ModelRowsPostgresTests covers the tables).
public class ModellingRunnerTests
{
    private const int Slots = 30;
    private static readonly DateTimeOffset TrainingEnrolled = Now.AddDays(-200);
    private static readonly DateTimeOffset FreezeRun = Now.AddDays(-100);
    private static readonly DateTimeOffset TestEnrolled = FreezeRun.AddDays(1);

    private static FormatPredictorSettingsView World() => Settings() with
    {
        StratumTarget = Slots,
        Models = new ModelsSettingsView(21, 30, 21, 3, 7, 30, 5, 0.8, 10, 0.005, 280, 7, 20, 7),
    };

    private static (ApplicationDbContext Db, Guid[] Formats) Seed()
    {
        var db = CreateContext();
        Guid[] formats = [ResultsSeed.AddFormat(db, "story").Id, ResultsSeed.AddFormat(db, "list", FormatLength.LikelyShort).Id];
        foreach (var (format, i) in formats.Select((f, i) => (f, i)))
        {
            for (var c = 0; c < 20; c++)
            {
                ResultsSeed.Enrolled(db, format, [.. Enumerable.Repeat(new SeedVideo(c < 6 + i), 5)], TrainingEnrolled);
            }
            for (var c = 0; c < Slots - 20; c++)
            {
                ResultsSeed.Enrolled(db, format, [.. Enumerable.Repeat(new SeedVideo(c < 3), 5)], TestEnrolled);
            }
        }
        db.SaveChanges();
        return (db, formats);
    }

    [Fact]
    public async Task RunAsync_FromCollectingToScored_WritesEachStageOnceAndTheScreenFollows()
    {
        var (db, _) = Seed();
        var s = World();

        var froze = await ModellingRunner.RunAsync(db, s, FreezeRun, CancellationToken.None);
        Assert.Equal(ModellingEndings.Finished, froze.Ending);
        Assert.True(froze.Froze);
        Assert.Equal(80, froze.Snapshots); // 40 training channels, an A and a B record each
        Assert.Single(await db.FormatModelFreezes.ToListAsync());
        // 1,000 and 10,000 views have enough successes; 100,000 has none. Four models at each fitted level.
        Assert.Equal(8, await db.FormatModelVersions.CountAsync());

        var early = await ModellingRunner.RunAsync(db, s, TestEnrolled.AddDays(29), CancellationToken.None);
        Assert.Equal(20, early.Snapshots); // the test channels' A records
        Assert.Equal(120, early.Predictions); // B1, A0 and A at two levels for each of 20 test channels

        var later = await ModellingRunner.RunAsync(db, s, TestEnrolled.AddDays(38), CancellationToken.None);
        Assert.Equal(20, later.Snapshots);
        Assert.Equal(40, later.Predictions); // B at two levels, once its record exists
        Assert.False(later.Scored);

        var scored = await ModellingRunner.RunAsync(db, s, TestEnrolled.AddDays(78 + 7 + 1), CancellationToken.None);
        Assert.True(scored.Scored);
        var verdict = Assert.Single(await db.FormatModelVerdicts.ToListAsync());
        Assert.Equal(20, verdict.TestChannels);
        Assert.Equal(20, verdict.ScoredChannels);
        Assert.Equal((await db.FormatModelFreezes.SingleAsync()).OutcomeSettingsHash, verdict.OutcomeSettingsHash);

        var again = await ModellingRunner.RunAsync(db, s, TestEnrolled.AddDays(90), CancellationToken.None);
        Assert.Equal(ModellingEndings.NothingToDo, again.Ending);
        Assert.Single(await db.FormatModelVerdicts.ToListAsync());

        var screen = await Screen(db, s with { Now = TestEnrolled.AddDays(90) });
        Assert.Equal("Scored", screen.Stage);
        Assert.NotNull(screen.Verdict);
        // Every model figure is visibly ours, not YouTube's (plan 1).
        Assert.Equal(("ours", "ours"), (screen.Source, screen.Verdict!.Source));
        Assert.All(screen.Owner?.Rows ?? [], r => Assert.Equal("ours", r.Source));
        Assert.Equal(20, screen.Freeze!.TestChannels);
        Assert.True(screen.Freeze.Closed);
    }

    // A YouTube view-count change announced after the freeze still splits epochs: every test channel's result spans
    // it, so none may be scored (plan 5.4, "never compare across a view-count change").
    [Fact]
    public async Task RunAsync_ViewCountChangeAddedAfterTheFreeze_LeavesCrossingChannelsOut()
    {
        var (db, _) = Seed();
        var s = World();
        await ModellingRunner.RunAsync(db, s, FreezeRun, CancellationToken.None);
        await ModellingRunner.RunAsync(db, s, TestEnrolled.AddDays(29), CancellationToken.None);
        await ModellingRunner.RunAsync(db, s, TestEnrolled.AddDays(38), CancellationToken.None);
        var change = DateOnly.FromDateTime(TestEnrolled.AddDays(40).UtcDateTime);
        var later = s with { Tracking = s.Tracking with { ViewCountEpochs = [.. s.Tracking.ViewCountEpochs, change] } };

        await ModellingRunner.RunAsync(db, later, TestEnrolled.AddDays(78 + 7 + 1), CancellationToken.None);

        var verdict = await db.FormatModelVerdicts.SingleAsync();
        Assert.Equal(0, verdict.ScoredChannels);
        Assert.Equal(ModelVerdictKind.NotEnoughData, verdict.ModelA);
        Assert.Contains(change, ModelJson.Read<VerdictFigures>(verdict.FiguresJson).ViewCountEpochs);
    }

    // Scoring reads only the stored probabilities, so a feature-set change after the last prediction was due must
    // not stop the one-time verdict.
    [Fact]
    public async Task RunAsync_FeatureSetChangedAfterEveryPredictionWasDue_StillScores()
    {
        var (db, formats) = Seed();
        var s = World();
        await AddOldFeatureSetFreezeAsync(db, s, formats);

        var report = await ModellingRunner.RunAsync(db, s, TestEnrolled.AddDays(78 + 7 + 1), CancellationToken.None);

        Assert.True(report.Scored);
        Assert.Single(await db.FormatModelVerdicts.ToListAsync());
    }

    private static async Task AddOldFeatureSetFreezeAsync(ApplicationDbContext db, FormatPredictorSettingsView s, Guid[] formats)
    {
        var settings = FrozenSettings.From(s) with { FeatureSetVersion = "fs-0" };
        db.FormatModelFreezes.Add(new FormatModelFreeze
        {
            FrozenAt = FreezeRun, OutcomeSettingsJson = ModelJson.Write(settings), OutcomeSettingsHash = new string('0', 64),
            RangeTail = 0.005, AcceptedLabellerVersions = [], FormatIds = [.. formats], SlotsPerFormat = Slots,
            TestCloseBy = FreezeRun.AddDays(280), GraceDays = 7, TrainingChannels = 40, Source = DataSource.Fixture,
        });
        await db.SaveChangesAsync();
    }

    // "Should I start this?" is built at the freeze from Model A at the headline level. Every training channel here
    // was older and busier than a brand-new one, so none sits near the row and the page must call it extrapolation.
    [Fact]
    public async Task RunAsync_Freeze_StoresTheOwnerTableWithRangesAndTheNearCount()
    {
        var (db, formats) = Seed();
        var s = World();

        await ModellingRunner.RunAsync(db, s, FreezeRun, CancellationToken.None);

        var freeze = await FreezeStore.LoadAsync(db, DataSource.Fixture, s.Tracking.ViewCountEpochs, CancellationToken.None);
        var a = freeze!.At(freeze.Settings.HeadlineLevel).Single(v => v.Row.Kind == FormatModelKind.A).Model;
        var owner = Assert.IsType<OwnerTable>(a.Owner);
        Assert.Equal(formats.Order(), owner.Cells.Select(c => c.FormatId).Order());
        Assert.All(owner.Cells.SelectMany(c => new[] { c.Long, c.Shorts }),
            r => Assert.InRange(r.Estimate, r.Low, r.High));
        Assert.Equal(0, owner.NearCount);
        Assert.StartsWith("Only 0 training channels started like this", ModelsWording.Owner(owner.NearCount < OwnerTable.FewNear, owner.NearCount));
        Assert.All(freeze.Versions.Where(v => v != freeze.At(freeze.Settings.HeadlineLevel).Single(x => x.Row.Kind == FormatModelKind.A)),
            v => Assert.Null(v.Model.Owner));
    }

    // The score is fixed once written: a later change to the live minimum must not change the stored verdict or the
    // sentence the page builds from it (plan 5.3).
    [Fact]
    public async Task Screen_AfterALiveSettingsChange_StillShowsTheStoredVerdict()
    {
        var (db, _) = Seed();
        var s = World();
        foreach (var at in new[] { FreezeRun, TestEnrolled.AddDays(29), TestEnrolled.AddDays(38), TestEnrolled.AddDays(78 + 7 + 1) })
        {
            await ModellingRunner.RunAsync(db, s, at, CancellationToken.None);
        }
        var before = await Screen(db, s with { Now = TestEnrolled.AddDays(90) });

        var changed = s with { Now = TestEnrolled.AddDays(90), Models = s.Models with { MinScoredChannels = 1, RangeTail = 0.2 } };
        await ModellingRunner.RunAsync(db, changed, TestEnrolled.AddDays(91), CancellationToken.None);
        var after = await Screen(db, changed);

        Assert.Equal((before.Verdict!.ModelA, before.Verdict.SentenceA, before.Verdict.SentenceB),
            (after.Verdict!.ModelA, after.Verdict.SentenceA, after.Verdict.SentenceB));
        Assert.Single(await db.FormatModelVerdicts.ToListAsync());
    }

    // A frozen model reads its columns in the order of the feature set it was fitted with. If the code's feature set
    // has changed since, predicting would feed it the wrong columns without any error, so the run must refuse.
    [Fact]
    public async Task RunAsync_FeatureSetChangedSinceTheFreeze_Refuses()
    {
        var (db, formats) = Seed();
        var s = World();
        await AddOldFeatureSetFreezeAsync(db, s, formats);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ModellingRunner.RunAsync(db, s, TestEnrolled.AddDays(29), CancellationToken.None));

        Assert.Contains("fs-0", error.Message, StringComparison.Ordinal);
        Assert.Empty(await db.FormatPredictions.ToListAsync());
    }

    [Fact]
    public async Task RunAsync_BeforeTrainingResultsAreDue_WritesRecordsButDoesNotFreeze()
    {
        var (db, _) = Seed();
        var s = World();

        var report = await ModellingRunner.RunAsync(db, s, TrainingEnrolled.AddDays(40), CancellationToken.None);

        Assert.False(report.Froze);
        Assert.Equal(FreezeBlock.TooFewChannels, report.Gate!.Block);
        Assert.Empty(await db.FormatModelFreezes.ToListAsync());
        var screen = await Screen(db, s with { Now = TrainingEnrolled.AddDays(40) });
        Assert.Equal("Collecting", screen.Stage);
        Assert.Equal(0, screen.Gate!.TrainingChannels);
    }

    [Fact]
    public async Task RunAsync_LiveSourceWithoutApproval_ReadsAndWritesNothing()
    {
        var (db, _) = Seed();
        var s = World() with { Source = FormatPredictorSource.YouTubeApi, DerivedMetricsApproved = false };

        var report = await ModellingRunner.RunAsync(db, s, FreezeRun, CancellationToken.None);

        Assert.Equal(ModellingEndings.NotApproved, report.Ending);
        Assert.Empty(await db.ModelFeatureSnapshots.ToListAsync());
    }

    private static async Task<PBA.Application.Features.FormatPredictor.Dtos.FormatPredictorModelsDto> Screen(
        ApplicationDbContext db, FormatPredictorSettingsView s)
    {
        var reader = new Mock<IFormatPredictorSettingsReader>();
        reader.Setup(r => r.Read()).Returns(s);
        var result = await new GetFormatPredictorModels.Handler(db, reader.Object)
            .Handle(new GetFormatPredictorModels.Query(), CancellationToken.None);
        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        return result.Value!;
    }
}
