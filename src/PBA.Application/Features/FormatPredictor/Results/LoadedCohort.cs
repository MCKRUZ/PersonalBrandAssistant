using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>What the results page reads from the active source, in plain records the builders can test without
/// a database.</summary>
public sealed record LoadedCohort(
    IReadOnlyList<FormatDefinition> Formats, IReadOnlyList<LoadedChannel> Channels, IReadOnlyList<long> StoredLevels,
    LoadedLabels Labels);

/// <summary>
/// One found channel. Rejection is set only for a Rejected channel (Unclassified when its latest decision is
/// missing or unlabelled). WindowClosedAt and ChecksSucceeded come from its coverage row: null and 0 without one.
/// Videos are its window videos, filled only for enrolled channels.
/// </summary>
public sealed record LoadedChannel(
    Guid Id, Guid FormatId, CohortStatus Status, DateTimeOffset FirstFoundAt, DateTimeOffset? EnrolledAt,
    int? AgeAtEnrolmentDays, int? UploadsSeenAtEnrolment, double? UploadsPerWeekAtEnrolment, RejectionBucket? Rejection,
    DateTimeOffset? WindowClosedAt, int ChecksSucceeded, IReadOnlyList<WindowVideoFacts> Videos);

/// <summary>The configured labeller version's record and its finished labels, per channel: a format, or null for
/// "none of these". Record is null when that version never ran on this source.</summary>
public sealed record LoadedLabels(string LabellerVersion, LabellerVersionRecord? Record, ILookup<Guid, Guid?> ByChannel);
