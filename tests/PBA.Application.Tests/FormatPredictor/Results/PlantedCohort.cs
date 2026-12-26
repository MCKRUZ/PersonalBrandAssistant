using MathNet.Numerics.Distributions;
using PBA.Application.Features.FormatPredictor.Results.Statistics;

namespace PBA.Application.Tests.FormatPredictor.Results;

/// <summary>A planted world: true per-format rates and channel counts, both drawn from the seed's generator.</summary>
public sealed record PlantedWorld(string Name, Func<Random, double[]> Truth, Func<Random, int[]> Channels);

/// <summary>How the estimator did on a world, averaged over seeds. Shares are 0 to 1.</summary>
public sealed record WorldScore(double Coverage, double ExtremesCoverage, double Bias, double LeaderInTopThree,
    double NamedByProbability, double UpperAboveTruth, double Detected, double NamedByFullRule)
{
    public override string ToString() =>
        $"cov={Coverage:F3} ext={ExtremesCoverage:F3} bias={Bias:+0.000;-0.000} top3={LeaderInTopThree:F2} " +
        $"namedProb={NamedByProbability:F3} upper={UpperAboveTruth:F3} detect={Detected:F3} namedFull={NamedByFullRule:F3}";
}

/// <summary>
/// Draws channel counts straight from known per-format rates and scores the estimator on them, as the
/// prototype (planning/format-predictor/prototypes/b1_prototype.py) does: 40 formats, 4,000 draws, the
/// 4 highest and 4 lowest true rates as the extremes, 100 bootstrap runs for the spread test.
/// </summary>
public static class PlantedCohort
{
    public const int Formats = 40;
    public const int Draws = 4000;
    public const int BootstrapRuns = 100;

    public static PlantedWorld BetaDrawn(string name, Func<Random, int[]> channels) =>
        new(name, r => [.. Enumerable.Range(0, Formats).Select(_ => Beta.Sample(r, 2, 14))], channels);

    public static PlantedWorld Flat(string name, double rate, Func<Random, int[]> channels) =>
        new(name, _ => [.. Enumerable.Repeat(rate, Formats)], channels);

    public static int[] Each(int n) => [.. Enumerable.Repeat(n, Formats)];

    public static int[] Uneven(Random r) => [.. Enumerable.Range(0, Formats).Select(_ => r.Next(5, 51))];

    public static WorldScore Score(PlantedWorld world, int seeds, bool spread)
    {
        var scores = Enumerable.Range(0, seeds).Select(seed => ScoreSeed(world, seed, spread)).ToList();
        return new WorldScore(scores.Average(s => s.Coverage), scores.Average(s => s.ExtremesCoverage),
            scores.Average(s => s.Bias), scores.Average(s => s.LeaderInTopThree), scores.Average(s => s.NamedByProbability),
            scores.Average(s => s.UpperAboveTruth), scores.Average(s => s.Detected), scores.Average(s => s.NamedByFullRule));
    }

    private static WorldScore ScoreSeed(PlantedWorld world, int seed, bool spread)
    {
        var random = new Random(seed);
        var truth = world.Truth(random);
        var channels = world.Channels(random);
        FormatCount[] counts = [.. truth.Zip(channels, (p, n) => new FormatCount(Binomial.Sample(random, p, n), n))];
        var fit = B1Estimator.Fit(counts, Draws, seed);
        var ranges = Enumerable.Range(0, Formats).Select(fit.Range).ToArray();
        var inside = ranges.Select((r, g) => truth[g] >= r.Low && truth[g] <= r.High ? 1.0 : 0.0).ToArray();
        var order = Enumerable.Range(0, Formats).OrderBy(g => truth[g]).ToArray();
        var leader = fit.Leader();
        var named = fit.BeatsEveryOther(leader) >= 0.9 ? 1.0 : 0.0;
        var (detected, namedFull) = spread ? Spread(fit, counts, seed) : (0.0, 0.0);
        return new WorldScore(
            inside.Average(),
            order.Take(4).Concat(order.TakeLast(4)).Average(g => inside[g]),
            (ranges.Average(r => r.Estimate) - truth.Average()) / truth.Average(),
            order.TakeLast(3).Contains(leader) ? 1 : 0,
            named,
            ranges.Select((r, g) => r.High > truth[g] ? 1.0 : 0.0).Average(),
            detected,
            namedFull);
    }

    private static (double Detected, double Named) Spread(B1Fit fit, FormatCount[] counts, int seed)
    {
        var test = SpreadTest.Run(fit.Grid, counts, BootstrapRuns, seed + 100_000);
        var verdict = BestFormatRule.Decide(fit, fit, test, true, true, 0.10, 0.9);
        return (test.Detected(0.10) ? 1 : 0, verdict.Named ? 1 : 0);
    }
}
