namespace PBA.Infrastructure.Configuration;

/// <summary>Startup checks for <see cref="FormatPredictorModelsOptions"/>.</summary>
internal static class FormatPredictorModelsValidation
{
    private const string Prefix = FormatPredictorOptions.SectionName + ":Models";

    public static void Validate(FormatPredictorModelsOptions m, List<string> failures)
    {
        if (m.AsOfDaysA < m.EarlyDays || m.AsOfDaysB < m.AsOfDaysA)
        {
            failures.Add($"{Prefix}: AsOfDaysA must be at least EarlyDays, and AsOfDaysB at least AsOfDaysA.");
        }
        if (m.EarlyVideos < 1 || m.LabelWaitDays < 0 || m.GraceDays < 0 || m.Refits < 1)
        {
            failures.Add($"{Prefix}: EarlyVideos and Refits must be at least 1; LabelWaitDays and GraceDays at least 0.");
        }
        if (m.MinTrainingChannels < 1 || m.MinTrainingSuccesses < 1 || m.MinScoredChannels < 1 || m.TestCloseDays < 1)
        {
            failures.Add($"{Prefix}: the channel minimums and TestCloseDays must be at least 1.");
        }
        if (m.LabelShareRequired is < 0 or > 1 || m.RangeTail is <= 0 or >= 0.5)
        {
            failures.Add($"{Prefix}: LabelShareRequired must be within 0 to 1, and RangeTail above 0 and below 0.5.");
        }
    }
}
