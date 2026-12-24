using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.Models.ModelTestData;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>A frozen model is stored as JSON and must predict exactly the same once read back (plan 3.2: repeatable).</summary>
public class ModelJsonTests
{
    private static IReadOnlyList<TrainingChannel> Training()
    {
        var random = new Random(3);
        return [.. Enumerable.Range(0, 80).Select(i =>
        {
            var format = i % 2 == 0 ? F1 : F2;
            var f = i % 5 == 0 ? Record(format, i % 4) : Record(format, i % 4, Video(shorts: i % 3 == 0));
            var success = random.NextDouble() < (format == F1 ? 0.6 : 0.3);
            return new TrainingChannel(Guid.NewGuid(), f, f, Levels.ToDictionary(l => l, l => l == 100000 ? false : success));
        })];
    }

    [Fact]
    public void FittedModels_ReadBackFromJson_PredictExactlyTheSame()
    {
        var models = Freezer.Fit(Training(), [F1, F2], Settings(), null);
        var probes = new[] { Record(F1, 1, Video(shorts: true)), Record(F2), Record(Guid.NewGuid(), 2, Video()) };

        Assert.Contains(models, m => m.Kind == FormatModelKind.A && m.Owner is not null);
        foreach (var m in models)
        {
            var back = ModelJson.Read<FittedModel>(ModelJson.Write(m));
            Assert.Equal(probes.Select(p => m.Predict(p, null)), probes.Select(p => back.Predict(p, null)));
            Assert.Equal(ModelJson.Write(m), ModelJson.Write(back));
        }
    }

    [Fact]
    public void FrozenSettings_RoundTrip()
    {
        var s = Settings(epochs: [new DateOnly(2026, 3, 1)]);

        var back = ModelJson.Read<FrozenSettings>(ModelJson.Write(s));

        Assert.Equal(ModelJson.Write(s), ModelJson.Write(back));
        Assert.Equal(s.Outcome.ResultDueDays, back.Outcome.ResultDueDays);
    }
}
