using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;
using static PBA.Application.Tests.FormatPredictor.Results.PlantedCohort;

namespace PBA.Application.Tests.FormatPredictor.Results;

// The handoff: "generate a synthetic dataset where the true answer is known, and show that the code recovers
// it. Include one where format has no effect, and show that the code finds nothing." Thresholds are the
// slice 5 plan's table 7.1, measured on the prototype of this exact method before any C# was written.
[Trait("Category", "Slow")]
public class PlantedCohortTests(ITestOutputHelper output)
{
    private const int CoverageSeeds = 200;
    private const int SpreadSeeds = 60;

    private WorldScore Run(PlantedWorld world, int seeds, bool spread)
    {
        var clock = Stopwatch.StartNew();
        var score = Score(world, seeds, spread);
        output.WriteLine($"{world.Name}: {score} ({seeds} seeds, {clock.Elapsed.TotalSeconds:F1}s)");
        return score;
    }

    [Fact]
    public void BetaDrawn_FiftyEach_RangesHoldTheTruth()
    {
        var s = Run(BetaDrawn("Beta(2,14), 50 each", _ => Each(50)), CoverageSeeds, false);

        Assert.InRange(s.Coverage, 0.85, 0.95);
        Assert.True(s.ExtremesCoverage >= 0.75, $"extremes {s.ExtremesCoverage}");
        Assert.InRange(s.Bias, -0.10, 0.10);
    }

    [Fact]
    public void BetaDrawn_FiveEach_RangesHoldTheTruth()
    {
        var s = Run(BetaDrawn("Beta(2,14), 5 each", _ => Each(5)), CoverageSeeds, false);

        Assert.InRange(s.Coverage, 0.85, 0.97);
        Assert.True(s.ExtremesCoverage >= 0.70, $"extremes {s.ExtremesCoverage}");
    }

    [Fact]
    public void BetaDrawn_UnevenCounts_RangesHoldTheTruth()
    {
        var s = Run(BetaDrawn("Beta(2,14), 5 to 50 each", Uneven), CoverageSeeds, false);

        Assert.InRange(s.Coverage, 0.85, 0.95);
        Assert.True(s.ExtremesCoverage >= 0.70, $"extremes {s.ExtremesCoverage}");
    }

    [Fact]
    public void EvenGrid_RangesHoldTheTruth_LeaderUsuallyNearTheTop()
    {
        var grid = new PlantedWorld("even grid 2% to 30%, 50 each",
            r => [.. Enumerable.Range(0, Formats).Select(i => 0.02 + (0.28 * i / (Formats - 1))).OrderBy(_ => r.Next())],
            _ => Each(50));

        var s = Run(grid, CoverageSeeds, false);

        Assert.InRange(s.Coverage, 0.85, 0.95);
        Assert.True(s.ExtremesCoverage >= 0.75, $"extremes {s.ExtremesCoverage}");
        Assert.True(s.LeaderInTopThree >= 0.40, $"top 3 {s.LeaderInTopThree}");
    }

    [Theory]
    [InlineData(50)]
    [InlineData(5)]
    [InlineData(0)]
    public void NoEffect_NamesNoBestFormat(int each)
    {
        var name = each == 0 ? "no effect, 5 to 50 each" : $"no effect, {each} each";
        var s = Run(Flat(name, 0.10, r => each == 0 ? Uneven(r) : Each(each)), CoverageSeeds, false);

        Assert.True(s.NamedByProbability <= 0.05, $"named {s.NamedByProbability}");
    }

    [Fact]
    public void RareLevel_UpperBoundsAboveTruth_NoBestNamed()
    {
        var s = Run(Flat("rare 0.5%, 50 each", 0.005, _ => Each(50)), CoverageSeeds, false);

        Assert.True(s.UpperAboveTruth >= 0.85, $"upper {s.UpperAboveTruth}");
        Assert.True(s.Bias < 0.40, $"bias {s.Bias}");
        Assert.True(s.NamedByProbability <= 0.05, $"named {s.NamedByProbability}");
    }

    // The spread test (4.4) and the full naming rule (4.5), at the prototype's 60 seeds and 100 runs.
    [Theory]
    [InlineData(50)]
    [InlineData(5)]
    [InlineData(0)]
    public void SpreadTest_NoEffect_RarelySaysFormatsDiffer(int each)
    {
        var name = each == 0 ? "no effect, 5 to 50 each" : $"no effect, {each} each";
        var s = Run(Flat(name, 0.10, r => each == 0 ? Uneven(r) : Each(each)), SpreadSeeds, true);

        Assert.True(s.Detected <= 0.20, $"differ {s.Detected}");
        Assert.True(s.NamedByFullRule <= 0.05, $"named {s.NamedByFullRule}");
    }

    [Fact]
    public void SpreadTest_RareNoEffect_RarelySaysFormatsDiffer()
    {
        var s = Run(Flat("rare 0.5%, 50 each", 0.005, _ => Each(50)), SpreadSeeds, true);

        Assert.True(s.Detected <= 0.20, $"differ {s.Detected}");
        Assert.True(s.NamedByFullRule <= 0.05, $"named {s.NamedByFullRule}");
    }

    [Theory]
    [InlineData(50)]
    [InlineData(0)]
    public void SpreadTest_RealDifferences_Detected(int each)
    {
        var name = each == 0 ? "Beta(2,14), 5 to 50 each" : $"Beta(2,14), {each} each";
        var s = Run(BetaDrawn(name, r => each == 0 ? Uneven(r) : Each(each)), SpreadSeeds, true);

        Assert.True(s.Detected >= 0.90, $"differ {s.Detected}");
    }

    // Little power with few channels: reported for the record, with no threshold (plan 7.1).
    [Fact]
    public void SpreadTest_FiveEach_PowerReported()
    {
        var s = Run(BetaDrawn("Beta(2,14), 5 each", _ => Each(5)), SpreadSeeds, true);

        Assert.InRange(s.Detected, 0, 1);
    }

    [Fact]
    public void ClearWinner_DetectedAndNamed()
    {
        var winner = new PlantedWorld("clear winner 35% vs 10%, 100 each",
            _ => [0.35, .. Enumerable.Repeat(0.10, Formats - 1)], _ => Each(100));

        var s = Run(winner, SpreadSeeds, true);

        Assert.True(s.Detected >= 0.85, $"differ {s.Detected}");
        Assert.True(s.NamedByFullRule >= 0.75, $"named {s.NamedByFullRule}");
    }
}
