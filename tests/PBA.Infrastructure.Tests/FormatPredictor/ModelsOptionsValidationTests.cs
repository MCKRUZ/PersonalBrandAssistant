using System.Text.Json;
using Microsoft.Extensions.Options;
using PBA.Infrastructure.Configuration;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The model settings decide what the one test means (slice 7 plan Q37, Q40, Q41): a setting that makes the test
// impossible or meaningless must stop the app rather than quietly change the verdict.
public class ModelsOptionsValidationTests
{
    private static ValidateOptionsResult Validate(FormatPredictorModelsOptions models) =>
        new FormatPredictorOptionsValidator(new TestHostEnvironment("Development"), TimeZoneInfo.FindSystemTimeZoneById, () => null)
            .Validate(Options.DefaultName, new FormatPredictorOptions { Models = models });

    [Fact]
    public void ModelsDefaults_MatchTheApprovedPlan()
    {
        var m = new FormatPredictorModelsOptions();

        Assert.Equal((21, 30, 21, 3, 7, 600, 20, 0.8, 400, 0.005, 280, 7, 200),
            (m.AsOfDaysA, m.AsOfDaysB, m.EarlyDays, m.EarlyVideos, m.LabelWaitDays, m.MinTrainingChannels, m.MinTrainingSuccesses,
                m.LabelShareRequired, m.MinScoredChannels, m.RangeTail, m.TestCloseDays, m.GraceDays, m.Refits));
        Assert.True(Validate(m).Succeeded);
    }

    public static TheoryData<FormatPredictorModelsOptions> Bad() =>
    [
        new() { AsOfDaysA = 14 },          // before the early cut-off: the record can't see every early video
        new() { AsOfDaysB = 20 },          // Model B before Model A
        new() { EarlyVideos = 0 },
        new() { LabelShareRequired = 1.5 },
        new() { RangeTail = 0 },           // a range with no tail always "clears"
        new() { RangeTail = 0.5 },
        new() { MinScoredChannels = 0 },
        new() { TestCloseDays = 0 },
        new() { Refits = 0 },
        new() { AsOfDaysB = 75 },          // B's record (day 75 + 7) lands after the day-78 result: no B prediction ever
    ];

    [Theory]
    [MemberData(nameof(Bad))]
    public void Validate_RejectsSettingsThatBreakTheTest(FormatPredictorModelsOptions models)
    {
        var result = Validate(models);

        Assert.True(result.Failed);
        Assert.Contains("FormatPredictor:Models", result.FailureMessage);
    }

    // The test project has no JSON configuration provider, so the block is read with System.Text.Json.
    [Fact]
    public void AppSettings_ModelsBlock_MatchesDefaults()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "PBA.Api", "appsettings.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "src", "PBA.Api", "appsettings.json")));
        var block = doc.RootElement.GetProperty("FormatPredictor").GetProperty("Models");
        var stored = block.Deserialize<FormatPredictorModelsOptions>()!;

        Assert.Equal(JsonSerializer.Serialize(new FormatPredictorModelsOptions()), JsonSerializer.Serialize(stored));
        Assert.Equal(14, block.EnumerateObject().Count());
    }
}
