using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Owner;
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
}
