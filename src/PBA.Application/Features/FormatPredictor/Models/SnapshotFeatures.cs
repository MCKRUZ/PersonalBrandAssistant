using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// The JSON a <c>ModelFeatureSnapshot</c> stores (slice 7 plan 3.1, 3.2): channel facts fixed at enrolment and the
/// counted early videos, at most 3 published by day 21, earliest first. Values are stored as read, missing left
/// missing; the freeze fills the gaps. Our own derived values only.
/// </summary>
public sealed record SnapshotFeatures(
    Guid FormatId, int? UploadsSeen, double? UploadsPerWeek, int? AgeDays, IReadOnlyList<SnapshotVideo> Videos);

/// <summary>
/// One counted early video. StoryType and LabellerVersion are null without a label finished by the end of the wait.
/// Day-7 flags are read for Model B only, from rows due by its as-of time; VanishedBeforeDay7 counts as not reaching
/// the level (slice 3, point 8).
/// </summary>
public sealed record SnapshotVideo(
    Guid VideoId, bool? LikelyShort, StoryType? StoryType, string? LabellerVersion,
    bool? Day7Level1, bool? Day7Level2, bool VanishedBeforeDay7);
