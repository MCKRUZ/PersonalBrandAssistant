namespace PBA.Infrastructure.Configuration;

/// <summary>Range checks for FormatPredictor:Results, called by FormatPredictorOptionsValidator.</summary>
internal static class FormatPredictorResultsValidation
{
    private const string Prefix = FormatPredictorOptions.SectionName + ":Results";

    public static void Validate(FormatPredictorResultsOptions r, List<string> failures)
    {
        // A share of 0 would keep every channel or none; a probability of 0.5 or less could name two leaders.
        (string Name, double Value, double Min, double Max)[] shares =
        [
            (nameof(r.PoorCoverageShare), r.PoorCoverageShare, 0.01, 1),
            (nameof(r.MissingShareLimit), r.MissingShareLimit, 0.01, 0.99),
            (nameof(r.SpreadTestAlpha), r.SpreadTestAlpha, 0.001, 0.5),
            (nameof(r.BestFormatProbability), r.BestFormatProbability, 0.51, 0.999),
            (nameof(r.GoodBetThreshold), r.GoodBetThreshold, 0.001, 0.99),
        ];
        foreach (var (name, value, min, max) in shares.Where(s => !(s.Value >= s.Min && s.Value <= s.Max)))
        {
            failures.Add($"{Prefix}:{name} must be {min} to {max}; was {value}.");
        }

        (string Name, int Value, int Min, int Max)[] counts =
        [
            (nameof(r.Draws), r.Draws, 1000, 100_000),
            (nameof(r.BootstrapRuns), r.BootstrapRuns, 100, 10_000),
        ];
        foreach (var (name, value, min, max) in counts.Where(c => c.Value < c.Min || c.Value > c.Max))
        {
            failures.Add($"{Prefix}:{name} must be {min} to {max}; was {value}.");
        }

        var bands = r.PaceBandsOrDefault();
        var ascending = bands.Zip(bands.Skip(1)).All(p => p.First < p.Second);
        if (bands.Count is < 1 or > 5 || !ascending || bands.Any(b => !(b > 0 && b <= 50)))
        {
            failures.Add($"{Prefix}:PaceBands must be 1 to 5 uploads-per-week values, above 0 and at most 50, ascending with no repeats.");
        }
    }
}
