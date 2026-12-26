using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Owner;

// Slice 8 plan, 4.1 and Q46: once Model A's verdict ships it, registration also locks Model A's figure for the format
// and planned length, from the frozen model's owner table, with no counts and the freeze's own outcome settings.
public class RegisterWithModelATests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Register_ModelAShips_LocksItsCell_OtherwiseNoModelA(bool ships)
    {
        using var w = new OwnerTestWorld();
        using var db = OwnerLeakOutputTests.StudyWorld();
        var s = OwnerLeakOutputTests.World();
        await ModellingRunner.RunAsync(db, s, OwnerLeakOutputTests.FreezeRun, CancellationToken.None);
        var freeze = (await FreezeStore.LoadAsync(db, DataSource.Fixture, s.Tracking.ViewCountEpochs, CancellationToken.None))!;
        var headline = freeze.Settings.HeadlineLevel;
        var version = freeze.At(headline).Single(v => v.Row.Kind == FormatModelKind.A);
        var cell = version.Model.Owner!.Cells[0];
        db.FormatModelVerdicts.Add(new FormatModelVerdict
        {
            FreezeId = freeze.Row.Id, TestClosedAt = s.Now, ScoredAt = s.Now, ModelA = ships ? ModelVerdictKind.Ships : ModelVerdictKind.DidNotBeat,
            ModelB = ModelVerdictKind.DidNotBeat, FiguresJson = "{}", OutcomeSettingsHash = "test", Source = DataSource.Fixture,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        w.Settings = s;

        var result = await new RegisterOwnerChannel.Handler(db, w.Reader, w.Client)
            .Handle(new RegisterOwnerChannel.Command(OwnerTestWorld.NewChannel, cell.FormatId, OwnerPlannedLength.Shorts), default);

        Assert.True(result.IsSuccess, string.Join(" ", result.Errors));
        var a = await db.OwnerPredictions.AsNoTracking().Where(p => p.Kind == OwnerPredictionKind.A).ToListAsync();
        if (!ships)
        {
            Assert.Empty(a);
            return;
        }

        var locked = Assert.Single(a);
        Assert.Equal((version.Row.Id, headline, null, null), (locked.ModelVersionId, locked.Level, locked.Successes, locked.Failures));
        Assert.Equal((cell.Shorts.Estimate, cell.Shorts.Low, cell.Shorts.High), (locked.Probability, locked.Low, locked.High));
        Assert.Equal(ModelJson.Write(freeze.Settings.At(headline)), locked.OutcomeSettingsJson);
    }

    // A locked prediction can never be corrected, so the planned length must pick its own figure. The planted world
    // gives Shorts and long videos the same figure, so the stored model is swapped for one where Shorts is half of long.
    [Theory]
    [InlineData(OwnerPlannedLength.Long)]
    [InlineData(OwnerPlannedLength.Shorts)]
    public async Task Register_ModelAShips_LocksTheFigureForThePlannedLength(OwnerPlannedLength length)
    {
        using var w = new OwnerTestWorld();
        using var db = OwnerLeakOutputTests.StudyWorld();
        var s = OwnerLeakOutputTests.World();
        await ModellingRunner.RunAsync(db, s, OwnerLeakOutputTests.FreezeRun, CancellationToken.None);
        var freeze = (await FreezeStore.LoadAsync(db, DataSource.Fixture, s.Tracking.ViewCountEpochs, CancellationToken.None))!;
        var version = freeze.At(freeze.Settings.HeadlineLevel).Single(v => v.Row.Kind == FormatModelKind.A);
        var cell = version.Model.Owner!.Cells[0];
        var shorts = new RateRange(cell.Long.Estimate / 2, cell.Long.Low / 2, cell.Long.High / 2);
        await ReplaceModelAsync(db, version, version.Model with
        {
            Owner = version.Model.Owner with { Cells = [.. version.Model.Owner.Cells.Select(c => c with { Shorts = shorts })] },
        });
        db.FormatModelVerdicts.Add(new FormatModelVerdict
        {
            FreezeId = freeze.Row.Id, TestClosedAt = s.Now, ScoredAt = s.Now, ModelA = ModelVerdictKind.Ships,
            ModelB = ModelVerdictKind.DidNotBeat, FiguresJson = "{}", OutcomeSettingsHash = "test", Source = DataSource.Fixture,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        w.Settings = s;

        var result = await new RegisterOwnerChannel.Handler(db, w.Reader, w.Client)
            .Handle(new RegisterOwnerChannel.Command(OwnerTestWorld.NewChannel, cell.FormatId, length), default);

        Assert.True(result.IsSuccess, string.Join(" ", result.Errors));
        var locked = await db.OwnerPredictions.AsNoTracking().SingleAsync(p => p.Kind == OwnerPredictionKind.A);
        var expected = length == OwnerPlannedLength.Shorts ? shorts : cell.Long;
        Assert.NotEqual(cell.Long.Estimate, shorts.Estimate);
        Assert.Equal((expected.Estimate, expected.Low, expected.High), (locked.Probability, locked.Low, locked.High));
    }

    // Versions are never edited, so the test deletes the row and stores it again under the same id with other figures.
    private static async Task ReplaceModelAsync(PBA.Infrastructure.Data.ApplicationDbContext db, LoadedVersion version, FittedModel model)
    {
        var row = version.Row;
        db.FormatModelVersions.Remove(await db.FormatModelVersions.SingleAsync(v => v.Id == row.Id));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        db.FormatModelVersions.Add(new FormatModelVersion
        {
            Id = row.Id, FreezeId = row.FreezeId, Kind = row.Kind, Level = row.Level, TrainingChannels = row.TrainingChannels,
            TrainingSuccesses = row.TrainingSuccesses, FeatureSetVersion = row.FeatureSetVersion, Seed = row.Seed,
            Penalty = row.Penalty, ModelJson = ModelJson.Write(model), CreatedAt = row.CreatedAt, Source = row.Source,
        });
        await db.SaveChangesAsync();
    }
}
