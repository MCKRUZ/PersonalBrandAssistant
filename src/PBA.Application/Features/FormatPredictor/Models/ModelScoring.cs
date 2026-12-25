using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// The figures a verdict stores (slice 7 plan 5.3): Brier score per model with its 95% range, paired gains with
/// their range at the ship level, calibration against the observed rate in 5 equal-count bins, the Shorts, long and
/// unknown splits and the worst case. Ranges resample channels with a fixed seed, so the same channels always give
/// the same figures.
/// </summary>
public static class ModelScoring
{
    public const int Resamples = 2000;
    public const int CalibrationBins = 5;
    public const double DisplayTail = 0.025;

    public static readonly (FormatModelKind Candidate, FormatModelKind Comparison)[] Comparisons =
    [
        (FormatModelKind.A, FormatModelKind.B1), (FormatModelKind.A, FormatModelKind.A0),
        (FormatModelKind.B, FormatModelKind.A), (FormatModelKind.B, FormatModelKind.B1),
        // Reported, never a ship condition (Q39).
        (FormatModelKind.A0, FormatModelKind.B1),
    ];

    public static LevelFigures Score(long level, IReadOnlyList<ScoredChannel> scored, IReadOnlyList<ScoredChannel> worstCase,
        double tail, int seed)
    {
        var kinds = scored.Count == 0 ? [] : scored[0].Predictions.Keys.Order().ToList();
        var brier = kinds.Select(k => new BrierFigure(k,
            Range([.. scored.Select(c => Squared(c, k))], DisplayTail, seed))).ToList();
        var calibration = kinds.Select(k => Calibrate(scored, k, seed)).ToList();
        var splits = new[] { "Shorts", "Long", "Unknown" }
            .Select(name => (name, rows: scored.Where(c => SplitOf(c) == name).ToList()))
            .Select(s => new SplitFigure(s.name, s.rows.Count, Gains(s.rows, tail, seed)))
            .ToList();
        return new LevelFigures(level, scored.Count, brier, Gains(scored, tail, seed), calibration, splits,
            Gains(worstCase, tail, seed), worstCase.Count);
    }

    /// <summary>The paired gains; none for an empty group (every test channel can drop out, plan 5.3).</summary>
    public static IReadOnlyList<GainFigure> Gains(IReadOnlyList<ScoredChannel> rows, double tail, int seed) => rows.Count == 0 ? [] :
    [
        .. Comparisons
            .Where(c => rows[0].Predictions.ContainsKey(c.Candidate) && rows[0].Predictions.ContainsKey(c.Comparison))
            .Select(c => new GainFigure(c.Candidate, c.Comparison,
                Range([.. rows.Select(r => Squared(r, c.Comparison) - Squared(r, c.Candidate))], tail, seed), rows.Count)),
    ];

    public static GainFigure? Gain(IEnumerable<GainFigure> gains, FormatModelKind candidate, FormatModelKind comparison) =>
        gains.FirstOrDefault(g => g.Candidate == candidate && g.Comparison == comparison);

    /// <summary>The mean of the values with a bootstrap range at the given one-sided tail.</summary>
    public static RangedValue Range(double[] values, double tail, int seed)
    {
        var random = new Random(seed);
        var n = values.Length;
        var means = new double[Resamples];
        for (var r = 0; r < Resamples; r++)
        {
            var sum = 0.0;
            for (var i = 0; i < n; i++)
            {
                sum += values[random.Next(n)];
            }
            means[r] = sum / n;
        }
        Array.Sort(means);
        return new RangedValue(values.Average(), Quantiles.OfSorted(means, tail), Quantiles.OfSorted(means, 1 - tail));
    }

    public static string SplitOf(ScoredChannel c) => c.ShortsShare switch
    {
        > 0.5 => "Shorts",
        < 0.5 => "Long",
        _ => "Unknown",
    };

    private static double Squared(ScoredChannel c, FormatModelKind k) => Math.Pow(c.Predictions[k] - (c.Succeeded ? 1 : 0), 2);

    private static CalibrationFigure Calibrate(IReadOnlyList<ScoredChannel> scored, FormatModelKind k, int seed)
    {
        var ordered = scored.OrderBy(c => c.Predictions[k]).ThenBy(c => c.ChannelId).ToList();
        var bins = Enumerable.Range(0, CalibrationBins)
            .Select(b => ordered.Where((_, i) => i * CalibrationBins / ordered.Count == b).ToList())
            .Where(rows => rows.Count > 0)
            .Select(rows => new CalibrationBin(rows.Average(c => c.Predictions[k]), rows.Average(c => c.Succeeded ? 1.0 : 0.0), rows.Count))
            .ToList();
        var observed = Range([.. scored.Select(c => c.Succeeded ? 1.0 : 0.0)], DisplayTail, seed);
        return new CalibrationFigure(k, scored.Average(c => c.Predictions[k]), observed, bins);
    }
}
