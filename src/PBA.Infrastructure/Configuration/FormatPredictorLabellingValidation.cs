namespace PBA.Infrastructure.Configuration;

/// <summary>Range checks for FormatPredictor:Labelling, called by FormatPredictorOptionsValidator.</summary>
internal static class FormatPredictorLabellingValidation
{
    private const string Prefix = FormatPredictorOptions.SectionName + ":Labelling";

    public static void Validate(FormatPredictorLabellingOptions l, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(l.Model))
        {
            failures.Add($"{Prefix}:Model is required.");
        }

        if (string.IsNullOrWhiteSpace(l.LabellerVersion) || l.LabellerVersion.Length > 32)
        {
            failures.Add($"{Prefix}:LabellerVersion must be 1 to 32 characters.");
        }

        (string Name, int Value, int Min, int Max)[] ranges =
        [
            (nameof(l.MaxAttempts), l.MaxAttempts, 1, 10),
            (nameof(l.MaxCallsPerVideo), l.MaxCallsPerVideo, 1, 20),
            (nameof(l.MaxCallsPerDay), l.MaxCallsPerDay, 1, 20000),
            (nameof(l.MaxRunMinutes), l.MaxRunMinutes, 1, 600),
            (nameof(l.ConsecutiveFailureStop), l.ConsecutiveFailureStop, 1, 20),
            (nameof(l.DelayMs), l.DelayMs, 0, 60000),
            (nameof(l.CheckSize), l.CheckSize, 10, 1000),
        ];
        foreach (var (name, value, min, max) in ranges.Where(r => r.Value < r.Min || r.Value > r.Max))
        {
            failures.Add($"{Prefix}:{name} must be {min} to {max}; was {value}.");
        }

        // Exhaustion by bad answers must be reachable before exhaustion by calls.
        if (l.MaxCallsPerVideo < l.MaxAttempts)
        {
            failures.Add($"{Prefix}:MaxCallsPerVideo must be >= MaxAttempts.");
        }
    }
}
