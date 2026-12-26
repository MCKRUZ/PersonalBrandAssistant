using System.Text.Json;
using Microsoft.Extensions.Options;
using PBA.Infrastructure.Configuration;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The results thresholds decide what the page says: a setting that keeps every channel, names two leaders or
// never names one must stop the app rather than quietly change the verdict.
public class ResultsOptionsValidationTests
{
    private static ValidateOptionsResult Validate(FormatPredictorResultsOptions results) =>
        new FormatPredictorOptionsValidator(new TestHostEnvironment("Development"), TimeZoneInfo.FindSystemTimeZoneById, () => null)
            .Validate(Options.DefaultName, new FormatPredictorOptions { Results = results });

    [Fact]
    public void ResultsDefaults_MatchOwnersSettledAnswers()
    {
        var r = new FormatPredictorResultsOptions();

        Assert.Equal((0.8, 0.5, 0.10, 0.9, 0.10, 8000, 500),
            (r.PoorCoverageShare, r.MissingShareLimit, r.SpreadTestAlpha, r.BestFormatProbability, r.GoodBetThreshold, r.Draws, r.BootstrapRuns));
        Assert.Equal([1.0, 3.0], r.PaceBandsOrDefault());
        Assert.True(Validate(r).Succeeded);
    }

    // The test project has no JSON configuration provider, so the block is read with System.Text.Json.
    [Fact]
    public void AppSettings_ResultsBlock_MatchesDefaults()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "PBA.Api", "appsettings.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "src", "PBA.Api", "appsettings.json")));
        var block = doc.RootElement.GetProperty("FormatPredictor").GetProperty("Results");
        var d = new FormatPredictorResultsOptions();

        Assert.Equal(d.PoorCoverageShare, block.GetProperty("PoorCoverageShare").GetDouble());
        Assert.Equal(d.MissingShareLimit, block.GetProperty("MissingShareLimit").GetDouble());
        Assert.Equal(d.SpreadTestAlpha, block.GetProperty("SpreadTestAlpha").GetDouble());
        Assert.Equal(d.BestFormatProbability, block.GetProperty("BestFormatProbability").GetDouble());
        Assert.Equal(d.GoodBetThreshold, block.GetProperty("GoodBetThreshold").GetDouble());
        Assert.Equal(d.PaceBandsOrDefault(), block.GetProperty("PaceBands").EnumerateArray().Select(e => e.GetDouble()));
        Assert.Equal(d.Draws, block.GetProperty("Draws").GetInt32());
        Assert.Equal(d.BootstrapRuns, block.GetProperty("BootstrapRuns").GetInt32());
    }

    [Theory]
    [InlineData(0.0, 0.5, 0.1, 0.9, 0.1, 8000, 500)]
    [InlineData(0.8, 1.0, 0.1, 0.9, 0.1, 8000, 500)]
    [InlineData(0.8, 0.5, 0.6, 0.9, 0.1, 8000, 500)]
    [InlineData(0.8, 0.5, 0.1, 0.5, 0.1, 8000, 500)]
    [InlineData(0.8, 0.5, 0.1, 0.9, 0.0, 8000, 500)]
    [InlineData(0.8, 0.5, 0.1, 0.9, 0.1, 999, 500)]
    [InlineData(0.8, 0.5, 0.1, 0.9, 0.1, 8000, 99)]
    [InlineData(double.NaN, 0.5, 0.1, 0.9, 0.1, 8000, 500)]
    public void OutOfRange_Fails(double coverage, double missing, double alpha, double best, double goodBet, int draws, int runs)
    {
        var result = Validate(new FormatPredictorResultsOptions
        {
            PoorCoverageShare = coverage, MissingShareLimit = missing, SpreadTestAlpha = alpha, BestFormatProbability = best,
            GoodBetThreshold = goodBet, Draws = draws, BootstrapRuns = runs,
        });

        Assert.True(result.Failed);
        Assert.Contains("FormatPredictor:Results", result.FailureMessage);
    }

    [Theory]
    [InlineData(new double[0])]
    [InlineData(new[] { 3.0, 1.0 })]
    [InlineData(new[] { 1.0, 1.0 })]
    [InlineData(new[] { 0.0, 3.0 })]
    [InlineData(new[] { 1.0, 2.0, 3.0, 4.0, 5.0, 6.0 })]
    public void BadPaceBands_Fail(double[] bands) =>
        Assert.True(Validate(new FormatPredictorResultsOptions { PaceBands = bands }).Failed);
}
