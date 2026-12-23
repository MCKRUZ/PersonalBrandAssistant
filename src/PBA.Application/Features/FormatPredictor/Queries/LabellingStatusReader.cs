using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>
/// The status report's labelling block for the active source and current labeller version. Video counts leave out
/// vanished videos and the videos of vanished channels, which the labeller skips. Channel formats use every labelled
/// video of an enrolled channel, vanished ones included, through <see cref="ChannelFormatRule"/>, so slice 5 can't
/// count them differently. Reads only.
/// </summary>
public static class LabellingStatusReader
{
    public const string PromptDriftWarning = "Labelling stopped: the formats changed since this labeller version first "
        + "ran. Set a new FormatPredictor:Labelling:LabellerVersion to label with the new prompt.";

    public static async Task<LabellingStatusDto> ReadAsync(IAppDbContext db, FormatPredictorSettingsView s, DataSource source,
        CancellationToken ct)
    {
        var version = s.Labelling.LabellerVersion;
        var record = await db.LabellerVersionRecords.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Source == source && r.LabellerVersion == version, ct);
        var formats = await ActiveLabelFormats.LoadAsync(db, ct);
        var drift = record is not null && formats.Count > 0
            && record.PromptHash != VideoLabelPrompt.Hash(VideoLabelPrompt.RenderSystem(formats));
        var calls = await db.LabellingCalls.CountAsync(c => c.Source == source && c.QuotaDay == s.CurrentQuotaDay, ct);
        var rows = await LoadRowsAsync(db, source, version, ct);
        var counted = rows.Where(r => !r.Vanished && !r.ChannelVanished).ToList();
        var oldest = counted.Where(IsPending).Select(r => (DateTimeOffset?)r.FirstSeenAt).Min();
        return new LabellingStatusDto(version, s.Labelling.Enabled, record is not null, drift, calls,
            s.Labelling.MaxCallsPerDay, oldest is { } o ? Math.Round((s.Now - o).TotalHours, 1) : null,
            Videos(counted), await ChannelsAsync(db, source, rows, ct), await ChecksAsync(db, source, version, ct));
    }

    private static bool Done(Row r) => r.LabelledAt is not null || r.ExhaustedAt is not null;

    // The labeller's own rule: a title and a length, and no finished label for this version.
    private static bool IsPending(Row r) => r.HasText && r.HasLength && !Done(r);

    private static LabelledVideosDto Videos(IReadOnlyList<Row> rows) => new(
        rows.Count(r => r.LabelledAt is not null && !r.IsNone),
        rows.Count(r => r.LabelledAt is not null && r.IsNone),
        rows.Count(IsPending),
        rows.Count(r => r.LabelledAt is null && r.ExhaustedAt is not null),
        rows.Count(r => r.HasText && !r.HasLength && !Done(r)),
        rows.Count(r => !r.HasText && !Done(r) && r.TitleChangedAt is null),
        rows.Count(r => !r.HasText && !Done(r) && r.TitleChangedAt is not null),
        rows.Count(r => r.LabelledAt is not null && r.TitleChangedAt > r.LabelledAt));

    private static async Task<ChannelFormatsDto> ChannelsAsync(IAppDbContext db, DataSource source, IReadOnlyList<Row> rows,
        CancellationToken ct)
    {
        var channels = await db.CohortChannels.AsNoTracking().Where(c => c.Source == source && c.Status == CohortStatus.Enrolled)
            .Select(c => new { c.Id, c.StratumFormatId }).ToListAsync(ct);
        var labelsBy = rows.Where(r => r.LabelledAt is not null).ToLookup(r => r.ChannelId, r => r.IsNone ? null : r.FormatId);
        var assigned = channels.Select(c => (c.StratumFormatId, Format: ChannelFormatRule.Assign([.. labelsBy[c.Id]]))).ToList();
        return new ChannelFormatsDto(
            assigned.Count(a => a.Format.Kind == ChannelFormatKind.Assigned),
            assigned.Count(a => a.Format.Kind == ChannelFormatKind.None),
            assigned.Count(a => a.Format.Kind == ChannelFormatKind.Mixed),
            assigned.Count(a => a.Format.Kind == ChannelFormatKind.TooFewLabels),
            assigned.Count(a => a.Format.Kind == ChannelFormatKind.Assigned && a.Format.FormatId != a.StratumFormatId));
    }

    private static async Task<LabelChecksDto> ChecksAsync(IAppDbContext db, DataSource source, string version, CancellationToken ct)
    {
        var samples = await db.LabelCheckSamples.AsNoTracking().Where(x => x.Source == source && x.LabellerVersion == version)
            .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var open = samples.FirstOrDefault(x => x.ClosedAt is null);
        LabelCheckProgressDto? progress = null;
        if (open is not null)
        {
            var answered = await db.LabelCheckItems.CountAsync(i => i.SampleId == open.Id && i.AnsweredAt != null, ct);
            progress = new LabelCheckProgressDto(open.Id, open.DrawnSize, answered);
        }

        return new LabelChecksDto(samples.Count, progress,
            [.. samples.Where(x => x.ClosedAt is not null).Select(x => new LabelCheckClosedDto(x.Id, x.ClosedAt!.Value, x.Gate))]);
    }

    private static async Task<List<Row>> LoadRowsAsync(IAppDbContext db, DataSource source, string version, CancellationToken ct) =>
        await (from v in db.CohortVideos.AsNoTracking()
               where v.Source == source
               join c in db.CohortChannels on v.CohortChannelId equals c.Id
               from l in db.VideoLabels.Where(l => l.CohortVideoId == v.Id && l.LabellerVersion == version).DefaultIfEmpty()
               select new Row(v.CohortChannelId, v.FirstSeenAt, v.TitleChangedAt, v.Status == VideoTrackingStatus.Vanished,
                   c.Status == CohortStatus.Vanished, db.CohortVideoText.Any(t => t.CohortVideoId == v.Id),
                   db.CohortVideoMetadata.Any(m => m.CohortVideoId == v.Id),
                   l == null ? null : l.LabelledAt, l == null ? null : l.ExhaustedAt, l != null && l.IsNoneOfThese,
                   l == null ? null : l.FormatDefinitionId))
            .ToListAsync(ct);

    private sealed record Row(Guid ChannelId, DateTimeOffset FirstSeenAt, DateTimeOffset? TitleChangedAt, bool Vanished,
        bool ChannelVanished, bool HasText, bool HasLength, DateTimeOffset? LabelledAt, DateTimeOffset? ExhaustedAt, bool IsNone, Guid? FormatId);
}
