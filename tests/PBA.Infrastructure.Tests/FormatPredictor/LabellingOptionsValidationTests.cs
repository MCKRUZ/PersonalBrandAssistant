using System.Text.Json;
using Microsoft.Extensions.Options;
using PBA.Infrastructure.Configuration;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Labelling spends money, so it ships off, and a setting that would let it spend without bound or never exhaust
// a video must stop the app.
public class LabellingOptionsValidationTests
{
    private static ValidateOptionsResult Validate(FormatPredictorLabellingOptions labelling) =>
        new FormatPredictorOptionsValidator(new TestHostEnvironment("Development"), TimeZoneInfo.FindSystemTimeZoneById, () => null)
            .Validate(Options.DefaultName, new FormatPredictorOptions { Labelling = labelling });

    [Fact]
    public void LabellingDefaults_MatchPlan_AndAreOff()
    {
        var l = new FormatPredictorLabellingOptions();

        Assert.False(l.Enabled);
        Assert.Equal("google/gemini-3.5-flash-lite", l.Model);
        Assert.Equal("v1", l.LabellerVersion);
        Assert.Equal(3, l.MaxAttempts);
        Assert.Equal(6, l.MaxCallsPerVideo);
        Assert.Equal(2000, l.MaxCallsPerDay);
        Assert.Equal(90, l.MaxRunMinutes);
        Assert.Equal(3, l.ConsecutiveFailureStop);
        Assert.Equal(500, l.DelayMs);
        Assert.Equal(100, l.CheckSize);
        Assert.True(Validate(l).Succeeded);
    }

    // The test project has no JSON configuration provider, so the block is read with System.Text.Json.
    [Fact]
    public void AppSettings_LabellingBlock_IsOff()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "PBA.Api", "appsettings.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "src", "PBA.Api", "appsettings.json")));
        var block = doc.RootElement.GetProperty("FormatPredictor").GetProperty("Labelling");

        Assert.False(block.GetProperty("Enabled").GetBoolean());
        Assert.Equal(new FormatPredictorLabellingOptions().Model, block.GetProperty("Model").GetString());
        Assert.Equal(2000, block.GetProperty("MaxCallsPerDay").GetInt32());
    }

    [Theory]
    [InlineData(0, 6, 2000, 100)]
    [InlineData(3, 2, 2000, 100)]
    [InlineData(3, 6, 0, 100)]
    [InlineData(3, 6, 20001, 100)]
    [InlineData(3, 6, 2000, 9)]
    public void OutOfRange_Fails(int maxAttempts, int maxCallsPerVideo, int maxCallsPerDay, int checkSize)
    {
        var result = Validate(new FormatPredictorLabellingOptions
        {
            MaxAttempts = maxAttempts, MaxCallsPerVideo = maxCallsPerVideo, MaxCallsPerDay = maxCallsPerDay, CheckSize = checkSize,
        });

        Assert.True(result.Failed);
        Assert.Contains("FormatPredictor:Labelling", result.FailureMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a-version-name-longer-than-32-chars")]
    public void BadLabellerVersion_Fails(string version) =>
        Assert.True(Validate(new FormatPredictorLabellingOptions { LabellerVersion = version }).Failed);
}
