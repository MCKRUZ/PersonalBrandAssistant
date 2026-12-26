namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>What one <see cref="ExistenceSweepStep"/> run did. Counts include only saved work; the stop codes are
/// the refusals that ended the BatchGetStats and Shared work, or null.</summary>
public sealed record ExistenceSweepRunResult(
    int VideosRefreshed,
    int VideosOmitted,
    int VideosFailed,
    int DetailsRefreshed,
    int ChannelsSeen,
    int ChannelMissesCounted,
    int ChannelsVanished,
    int ChannelSaveFailures,
    string? StatsStopCode,
    string? SharedStopCode);
