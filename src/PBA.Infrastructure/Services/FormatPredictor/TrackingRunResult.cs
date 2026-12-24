namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>Counts from one tracking run. A stop code names the refusal that ended that bucket's work, or is null.</summary>
public sealed record TrackingRunResult(
    int Readings,
    int Omitted,
    int ConfirmChecks,
    int MissesCounted,
    int VideosVanished,
    int ChannelsVanished,
    int UploadsChecksSucceeded,
    int UploadsChecksFailed,
    int VideosRegistered,
    int DetailsWritten,
    int OutcomesWritten,
    string? StatsStopCode,
    string? SharedStopCode)
{
    /// <summary>Daily readings due: tracked videos with no reading yet today.</summary>
    public int ReadingsDue { get; init; }

    /// <summary>Of those, how many YouTube answered (returned or omitted).</summary>
    public int ReadingsAnswered { get; init; }

    public StepOutcome ToOutcome() => StepOutcome.FromStops(StatsStopCode, SharedStopCode, ReadingsDue, ReadingsAnswered);
}
