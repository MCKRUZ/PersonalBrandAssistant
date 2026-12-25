namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// Fills missing values at the freeze (slice 7 plan 3.2): each column's average over the format's training channels,
/// else over all training channels, else 0. No missing-value flag, so the model can't learn "posted nothing yet, so it
/// fails". Stored with the frozen version, so a prediction can be repeated exactly.
/// </summary>
public sealed record Imputation(IReadOnlyDictionary<Guid, double[]> ByFormat, double[] Overall)
{
    public static Imputation Learn(IReadOnlyList<(Guid FormatId, double?[] Raw)> training)
    {
        var width = training.Count == 0 ? 0 : training[0].Raw.Length;
        var overall = Averages(training.Select(t => t.Raw).ToList(), width, null);
        var byFormat = training
            .GroupBy(t => t.FormatId)
            .ToDictionary(g => g.Key, g => Averages(g.Select(t => t.Raw).ToList(), width, overall));
        return new Imputation(byFormat, overall);
    }

    public double[] Fill(Guid formatId, double?[] raw)
    {
        var averages = ByFormat.TryGetValue(formatId, out var a) ? a : Overall;
        return [.. raw.Select((v, i) => v ?? averages[i])];
    }

    private static double[] Averages(List<double?[]> rows, int width, double[]? fallback) =>
        [.. Enumerable.Range(0, width).Select(i =>
        {
            var known = rows.Select(r => r[i]).Where(v => v is not null).Select(v => v!.Value).ToList();
            return known.Count > 0 ? known.Average() : fallback?[i] ?? 0.0;
        })];
}
