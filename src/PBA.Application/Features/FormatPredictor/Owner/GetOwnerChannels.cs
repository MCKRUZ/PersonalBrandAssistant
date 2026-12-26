using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Owner;

/// <summary>
/// The owner's registered channels on the owner source paired with the active one (slice 8 plan, section 7): each with
/// its predictions as locked, their scores once settled, and its notes; the Q49 summary; and the owner steps' last run.
/// Nothing here can edit or hide a prediction.
/// </summary>
public static class GetOwnerChannels
{
    public sealed record Query : IRequest<Result<OwnerChannelsDto>>;

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader)
        : IRequestHandler<Query, Result<OwnerChannelsDto>>
    {
        public async Task<Result<OwnerChannelsDto>> Handle(Query request, CancellationToken ct)
        {
            var s = settingsReader.Read();
            var source = (DataSource)s.Source;
            var channels = await LoadAsync(db, s, null, ct);
            var headline = s.Tracking.Levels[1];
            var window = CohortJudge.SettingsFor(s, headline, onTimeOnly: false).ObservationDays;
            return new OwnerChannelsDto(source.IsFixture(), channels, OwnerSummary.Build(channels, headline),
                await StepsAsync(db, source, ct), OwnerWording.Notes, s.Now, headline, OwnerWording.WindowStartsNow(window));
        }
    }

    public static async Task<OwnerChannelDto?> ReadOneAsync(IAppDbContext db, FormatPredictorSettingsView s, Guid id,
        CancellationToken ct) => (await LoadAsync(db, s, id, ct)).SingleOrDefault();

    private static async Task<IReadOnlyList<OwnerChannelDto>> LoadAsync(IAppDbContext db, FormatPredictorSettingsView s, Guid? only,
        CancellationToken ct)
    {
        var ownerSource = ((DataSource)s.Source).OwnerSourceFor();
        var channels = await db.CohortChannels.AsNoTracking()
            .Where(c => c.Source == ownerSource && (only == null || c.Id == only))
            .OrderBy(c => c.EnrolledAt).ToListAsync(ct);
        var ids = channels.Select(c => c.Id).ToList();
        var predictions = await db.OwnerPredictions.AsNoTracking().Where(p => ids.Contains(p.CohortChannelId))
            .OrderBy(p => p.Level).ThenBy(p => p.Kind).ToListAsync(ct);
        var predictionIds = predictions.Select(p => p.Id).ToList();
        var scores = await db.OwnerPredictionScores.AsNoTracking().Where(x => predictionIds.Contains(x.OwnerPredictionId))
            .ToDictionaryAsync(x => x.OwnerPredictionId, ct);
        var notes = await db.OwnerChannelNotes.AsNoTracking().Where(n => ids.Contains(n.CohortChannelId))
            .OrderBy(n => n.WrittenAt).ToListAsync(ct);
        var lastReads = await db.CohortChannelTracking.AsNoTracking().Where(t => ids.Contains(t.CohortChannelId))
            .ToDictionaryAsync(t => t.CohortChannelId, t => t.LastSuccessfulCheckAt, ct);
        var videos = await (
                from v in db.CohortVideos.AsNoTracking()
                where ids.Contains(v.CohortChannelId)
                join m in db.CohortVideoMetadata.AsNoTracking() on v.Id equals m.CohortVideoId into meta
                from m in meta.DefaultIfEmpty()
                select new { v.CohortChannelId, At = m != null ? m.PublishedAt : v.FirstSeenAt })
            .ToListAsync(ct);
        var formatIds = channels.Select(c => c.StratumFormatId).Distinct().ToList();
        var formats = await db.FormatDefinitions.AsNoTracking().Where(f => formatIds.Contains(f.Id))
            .ToDictionaryAsync(f => f.Id, f => f.Name, ct);

        return [.. channels.Select(c => Channel(c, [.. predictions.Where(p => p.CohortChannelId == c.Id)], scores,
            [.. notes.Where(n => n.CohortChannelId == c.Id)], formats.GetValueOrDefault(c.StratumFormatId, "Unknown format"),
            lastReads.GetValueOrDefault(c.Id), [.. videos.Where(v => v.CohortChannelId == c.Id).Select(v => v.At)], s))];
    }

    private static OwnerChannelDto Channel(CohortChannel c, IReadOnlyList<OwnerPrediction> predictions,
        IReadOnlyDictionary<Guid, OwnerPredictionScore> scores, IReadOnlyList<OwnerChannelNote> notes, string formatName,
        DateTimeOffset? lastReadAt, IReadOnlyList<DateTimeOffset> postedAt, FormatPredictorSettingsView s)
    {
        var registeredAt = c.EnrolledAt ?? c.FirstFoundAt;
        // The window and due date locked at registration; today's settings only for a channel with no prediction.
        var outcome = predictions.FirstOrDefault() is { } first
            ? ModelJson.Read<OutcomeSettings>(first.OutcomeSettingsJson)
            : CohortJudge.SettingsFor(s, s.Tracking.Levels[1], onTimeOnly: false);
        var dueDays = outcome.ResultDueDays;
        var length = predictions.FirstOrDefault()?.PlannedLength ?? OwnerPlannedLength.Long;
        return new OwnerChannelDto(c.Id, c.ChannelId, c.StratumFormatId, formatName, length, registeredAt,
            Math.Max(0, (int)(s.Now - registeredAt).TotalDays), registeredAt.AddDays(dueDays), c.Status,
            [.. predictions.Select(p => Prediction(p, scores.GetValueOrDefault(p.Id)))],
            [.. notes.Select(n => new OwnerNoteDto(n.Id, n.WrittenAt, n.Text))], lastReadAt,
            [.. postedAt.Order().Select(at => Math.Max(0, (int)(at - registeredAt).TotalDays))], outcome.ObservationDays);
    }

    private static OwnerPredictionDto Prediction(OwnerPrediction p, OwnerPredictionScore? x) => new(p.Id, p.Kind.ToString(), p.Level,
        p.Probability, p.Low, p.High, p.Channels, p.Successes, p.Failures, p.Epoch, p.PredictedAt,
        x is null ? null : new OwnerScoreDto(x.Ending.ToString(), OwnerScoreRule.IsScored(x.Ending), x.Reached, x.Brier,
            x.WorstCaseBrier, x.StoppedPosting, x.ScoredAt));

    // The latest run of each owner step, from the passes of the client's source (owner steps run in the study's passes).
    private static async Task<IReadOnlyList<OwnerStepDto>> StepsAsync(IAppDbContext db, DataSource source, CancellationToken ct)
    {
        string[] names = [CollectorStepNames.OwnerTracking, CollectorStepNames.OwnerExistenceSweep, CollectorStepNames.OwnerScoring];
        var runs = await (
                from r in db.CollectorStepRuns.AsNoTracking()
                join p in db.CollectorPassRuns.AsNoTracking() on r.CollectorPassRunId equals p.Id
                where p.Source == source && names.Contains(r.Step)
                select new OwnerStepDto(r.Step, r.Ending, r.EndedAt))
            .ToListAsync(ct);
        return [.. names.Select(n => runs.Where(r => r.Step == n).MaxBy(r => r.EndedAt)).OfType<OwnerStepDto>()];
    }
}
