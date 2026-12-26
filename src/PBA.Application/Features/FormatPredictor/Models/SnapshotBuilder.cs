using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>What a channel's feature record is built from, already cut to what was known in time.</summary>
public sealed record SnapshotInputs(
    CohortChannel Channel, IReadOnlyList<CohortVideo> Videos, IReadOnlyList<VideoLabel> Labels,
    IReadOnlyList<CohortVideoOutcome> Day7Rows);

/// <summary>
/// Builds one feature record (slice 7 plan 3.1, 3.2). Every cut-off is a fixed time after enrolment, so a record
/// written late, after an outage, comes out the same as one written on time.
/// </summary>
public static class SnapshotBuilder
{
    public static DateTimeOffset AsOf(CohortChannel channel, FormatModelKind kind, SnapshotRules m) =>
        channel.EnrolledAt!.Value.AddDays(kind == FormatModelKind.B ? m.AsOfDaysB : m.AsOfDaysA);

    /// <summary>Labels and readings count only if written by the end of the wait.</summary>
    public static DateTimeOffset ReadBy(DateTimeOffset asOf, SnapshotRules m) => asOf.AddDays(m.LabelWaitDays);

    /// <summary>A record is late when written more than a day after its wait ended.</summary>
    public static bool IsLate(DateTimeOffset asOf, DateTimeOffset now, SnapshotRules m) => now > ReadBy(asOf, m).AddDays(1);

    public static SnapshotFeatures Build(SnapshotInputs inputs, FormatModelKind kind, SnapshotRules m)
    {
        var c = inputs.Channel;
        var asOf = AsOf(c, kind, m);
        var readBy = ReadBy(asOf, m);
        var early = EarlyVideos(inputs.Videos, c.EnrolledAt!.Value.AddDays(m.EarlyDays), asOf, m.EarlyVideos, m);
        var labels = inputs.Labels
            .Where(l => l.StoryType is not null && l.LabelledAt is not null && l.LabelledAt <= readBy)
            .OrderBy(l => l.LabelledAt).ThenBy(l => l.Id)
            .ToLookup(l => l.CohortVideoId, l => new SnapshotLabel(l.StoryType!.Value, l.LabellerVersion));
        var rows = kind == FormatModelKind.B
            ? inputs.Day7Rows.Where(o => o.Day == m.EarlyReadingDay && o.DueAt <= asOf && o.SettledAt <= readBy)
                .ToDictionary(o => o.CohortVideoId)
            : [];
        var videos = early.Select(v => Video(v, [.. labels[v.Id]], rows.GetValueOrDefault(v.Id), asOf)).ToList();
        return new SnapshotFeatures(c.StratumFormatId, c.UploadsSeenAtEnrolment, c.UploadsPerWeekAtEnrolment, c.AgeAtEnrolmentDays,
            videos);
    }

    /// <summary>Window videos seen by the as-of time and published by the early cut-off, earliest first.</summary>
    public static IReadOnlyList<CohortVideo> EarlyVideos(IEnumerable<CohortVideo> videos, DateTimeOffset publishedBy,
        DateTimeOffset asOf, int max, SnapshotRules m) =>
        [.. videos.Where(v => v.FirstSeenAt <= asOf && m.PublishBasis(v.SettleBy) <= publishedBy)
            .OrderBy(v => m.PublishBasis(v.SettleBy)).ThenBy(v => v.Id).Take(max)];

    private static SnapshotVideo Video(CohortVideo v, IReadOnlyList<SnapshotLabel> labels, CohortVideoOutcome? row,
        DateTimeOffset asOf)
    {
        // Removed before the day-7 deadline counts as not reaching, as at day 14; the removal must be known by the as-of time.
        var vanished = row is { Status: ReadingStatus.Missing } && v.VanishedAt is not null && v.VanishedAt <= asOf
            && v.AbsentSince <= row.DueAt;
        return new SnapshotVideo(v.Id, v.LikelyShort, labels, row?.ReachedLevel1, row?.ReachedLevel2, vanished);
    }
}
