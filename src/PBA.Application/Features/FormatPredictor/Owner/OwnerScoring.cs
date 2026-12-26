using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Owner;

/// <summary>Ending is Finished, NothingToDo, or NotApproved for a live source without approval, as modelling's are.</summary>
public sealed record OwnerScoringReport(string Ending, int Open, int Scored);

/// <summary>
/// Scores the owner's predictions whose result has settled (slice 8 plan, 4.3). Each is judged by the study's outcome
/// rule with the settings stored in it, except the view-count change dates, which are read live so a change announced
/// after registration can still split the window; the score records the dates it used. A score is written once and
/// never changed. The due time runs from the channel's enrolment, which is its registration.
/// </summary>
public static class OwnerScoring
{
    public static async Task<OwnerScoringReport> RunAsync(IAppDbContext db, FormatPredictorSettingsView s, DateTimeOffset now,
        CancellationToken ct)
    {
        var source = ((DataSource)s.Source).OwnerSourceFor();
        if (!source.IsFixture() && !s.DerivedMetricsApproved)
        {
            return new OwnerScoringReport(ModellingEndings.NotApproved, 0, 0);
        }

        var open = await db.OwnerPredictions.AsNoTracking()
            .Where(p => p.Source == source && !db.OwnerPredictionScores.Any(x => x.OwnerPredictionId == p.Id))
            .ToListAsync(ct);
        if (open.Count == 0)
        {
            return new OwnerScoringReport(ModellingEndings.NothingToDo, 0, 0);
        }

        var stored = open.ToDictionary(p => p.Id, p => ModelJson.Read<OutcomeSettings>(p.OutcomeSettingsJson) with
        {
            ViewCountEpochs = s.Tracking.ViewCountEpochs,
        });
        var scored = 0;
        foreach (var readingDay in stored.Values.Select(o => o.ReadingDay).Distinct())
        {
            var cohort = await ResultsLoader.LoadAsync(db, source, readingDay, s.Labelling.LabellerVersion, ct);
            var channels = cohort.Channels.ToDictionary(c => c.Id);
            foreach (var group in open.Where(p => stored[p.Id].ReadingDay == readingDay).GroupBy(p => p.CohortChannelId))
            {
                if (!channels.TryGetValue(group.Key, out var channel) || channel.EnrolledAt is null)
                {
                    continue;
                }

                var scores = group.Select(p => Score(p, channel, stored[p.Id], s.Models.GraceDays, now)).OfType<OwnerPredictionScore>()
                    .ToList();
                db.OwnerPredictionScores.AddRange(scores);
                await db.SaveChangesAsync(ct);
                scored += scores.Count;
            }
        }

        return new OwnerScoringReport(ModellingEndings.Finished, open.Count, scored);
    }

    private static OwnerPredictionScore? Score(OwnerPrediction p, LoadedChannel c, OutcomeSettings settings, int graceDays,
        DateTimeOffset now)
    {
        var enrolledAt = c.EnrolledAt!.Value;
        var facts = new ChannelResultFacts(enrolledAt, c.Status, c.WindowClosedAt, c.UploadsSeenAtEnrolment, c.ChecksSucceeded,
            c.Videos);
        var result = ChannelOutcomeRule.Evaluate(facts, settings, now);
        if (OwnerScoreRule.Ending(result, enrolledAt.AddDays(settings.ResultDueDays + graceDays), now) is not { } ending)
        {
            return null;
        }

        var (reached, brier, worstCase) = OwnerScoreRule.Score(p.Probability, ending);
        return new OwnerPredictionScore
        {
            OwnerPredictionId = p.Id, Ending = ending, Reached = reached, Brier = brier, WorstCaseBrier = worstCase,
            StoppedPosting = result.IsQuitter, ViewCountEpochsJson = ModelJson.Write(settings.ViewCountEpochs), Source = p.Source,
        };
    }
}
