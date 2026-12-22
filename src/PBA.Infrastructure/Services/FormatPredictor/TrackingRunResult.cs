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
    string? SharedStopCode);
