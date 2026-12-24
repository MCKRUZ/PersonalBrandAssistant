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

    /// <summary>Videos awaiting a label when the run started.</summary>
    public int Awaiting { get; init; }

    public static LabellingRunResult Skipped(string code) => new(0, 0, 0, 0, 0, code);

    /// <summary>Labelling makes no YouTube calls, so its own stops never rerun and never count as refusals.</summary>
    public StepOutcome ToOutcome() => new(StopCode ?? StepOutcome.Finished, Awaiting, Labelled + Rejected, 0);
}
