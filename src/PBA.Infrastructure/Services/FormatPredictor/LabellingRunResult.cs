namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>One labelling run. StopCode is null when the run finished its candidates.</summary>
public sealed record LabellingRunResult(
    int Labelled, int Rejected, int CallFailures, int Exhausted, int SaveFailures, string? StopCode)
{
    public const string Disabled = "Disabled";
    public const string NotApproved = "NotApproved";
    public const string NoActiveFormats = "NoActiveFormats";
    public const string PromptDrift = "PromptDrift";
    public const string DailyCap = "DailyCap";
    public const string MaxRunMinutes = "MaxRunMinutes";
    public const string ConsecutiveFailures = "ConsecutiveFailures";

    public static LabellingRunResult Skipped(string code) => new(0, 0, 0, 0, 0, code);
}
