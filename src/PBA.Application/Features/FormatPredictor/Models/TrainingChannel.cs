namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// A training channel as the trainer sees it: its two snapshots and, per level, whether it succeeded. A level is
/// absent when the channel's result there is not a success or failure (missing, poorly watched, and so on).
/// Channels come in enrolment order, so cross-validation folds by time.
/// </summary>
public sealed record TrainingChannel(
    Guid ChannelId, SnapshotFeatures A, SnapshotFeatures B, IReadOnlyDictionary<long, bool> Succeeded);
