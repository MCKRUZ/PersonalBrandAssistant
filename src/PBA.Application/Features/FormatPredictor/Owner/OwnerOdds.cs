using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Owner;

/// <summary>
/// The predictions locked when the owner registers a channel (slice 8 plan, Q45): B1 for the chosen format and B0 at
/// every level, in the view-count epoch in force now, the one the channel will be measured in, read from the results
/// page's own table builder; and, when Model A ships, its "should I start this?" cell for the format and planned
/// length. Refused when the format has no finished channel in this epoch at some level: B1 would then borrow the
/// whole rate from the other formats, which isn't a prediction about this format.
/// </summary>
public static class OwnerOdds
{
    public static async Task<Result<IReadOnlyList<OwnerPrediction>>> ComputeAsync(IAppDbContext db, FormatPredictorSettingsView s,
        Guid channelRowId, Guid formatId, OwnerPlannedLength length, DateTimeOffset now, CancellationToken ct)
    {
        var source = (DataSource)s.Source;
        var ownerSource = source.OwnerSourceFor();
        var cohort = await ResultsLoader.LoadAsync(db, source, s.Tracking.ReadingDay, s.Labelling.LabellerVersion, ct);
        var format = cohort.Formats.FirstOrDefault(f => f.Id == formatId);
        if (format is null || !format.IsActive)
        {
            return Result<IReadOnlyList<OwnerPrediction>>.ValidationFailure(["Choose one of the study's active formats."]);
        }

        var epoch = ViewCountEpoch.Classify(now, 0, s.Tracking.ViewCountEpochs).EpochStartedOn;
        var headline = s.Tracking.Levels[1];
        var predictions = new List<OwnerPrediction>();
        foreach (var level in s.Tracking.Levels)
        {
            var settings = CohortJudge.SettingsFor(s, level, onTimeOnly: false);
            var enrolled = CohortJudge.Judge(cohort.Channels, settings, now)
                .Where(c => c.Epoch == epoch && c.Result is not null).ToList();
            var table = FormatTableBuilder.Build(enrolled, cohort.Formats, s.Results, level, headline, level == headline,
                isDefaultEpoch: false);
            var b1 = table.Rows.Single(r => r.FormatId == formatId).Rates.Headline;
            if (b1.N == 0)
            {
                return Result<IReadOnlyList<OwnerPrediction>>.ValidationFailure([
                    $"No channel in {format.Name} has finished at {level:N0} views since the current view-count epoch began. "
                    + "A prediction now would come entirely from the other formats."]);
            }

            var counts = Counts(enrolled, cohort.Formats);
            predictions.Add(OwnerPredictionRow.Build(channelRowId, OwnerPredictionKind.B1, null, formatId, length, b1.Estimate,
                b1.Low, b1.High, b1.N, b1.Successes, b1.Failures, epoch, settings,
                ModelJson.Write(new OwnerOddsInputs(counts, s.Results.Draws, FormatTableBuilder.HeadlineSeed, now)), ownerSource));
            var b0 = table.B0.Headline;
            predictions.Add(OwnerPredictionRow.Build(channelRowId, OwnerPredictionKind.B0, null, null, length, b0.Estimate, b0.Low,
                b0.High, b0.N, b0.Successes, b0.Failures, epoch, settings,
                ModelJson.Write(new OwnerOddsInputs([new OwnerFormatCount(null, b0.Successes, b0.N)], null, null, now)), ownerSource));
        }

        if (await ModelAAsync(db, s, channelRowId, formatId, length, epoch, now, ct) is { } a)
        {
            predictions.Add(a);
        }

        return predictions;
    }

    // Every format with a channel in the headline rate, in the order the table builder fits them.
    private static IReadOnlyList<OwnerFormatCount> Counts(IReadOnlyList<JudgedChannel> enrolled, IReadOnlyList<FormatDefinition> formats) =>
        [.. formats
            .Select(f => (f.Id, Count: RateCounting.Count(enrolled.Where(c => c.Channel.FormatId == f.Id).Select(c => c.Result!),
                RateWay.Headline)))
            .Where(x => x.Count.Channels > 0)
            .Select(x => new OwnerFormatCount(x.Id, x.Count.Successes, x.Count.Channels))];

    // Model A's cell, read only when its verdict ships it; a format with no cell gets no Model A prediction.
    private static async Task<OwnerPrediction?> ModelAAsync(IAppDbContext db, FormatPredictorSettingsView s, Guid channelRowId,
        Guid formatId, OwnerPlannedLength length, DateOnly? epoch, DateTimeOffset now, CancellationToken ct)
    {
        var source = (DataSource)s.Source;
        var freeze = await FreezeStore.LoadAsync(db, source, s.Tracking.ViewCountEpochs, ct);
        if (freeze is null)
        {
            return null;
        }

        var verdict = await db.FormatModelVerdicts.AsNoTracking().SingleOrDefaultAsync(v => v.FreezeId == freeze.Row.Id, ct);
        var version = freeze.At(freeze.Settings.HeadlineLevel).FirstOrDefault(v => v.Row.Kind == FormatModelKind.A);
        if (verdict?.ModelA != ModelVerdictKind.Ships || version?.Model.Owner is not { } table
            || table.Cells.FirstOrDefault(c => c.FormatId == formatId) is not { } cell)
        {
            return null;
        }

        var range = length == OwnerPlannedLength.Shorts ? cell.Shorts : cell.Long;
        var model = version.Model;
        var index = model.FormatIds.ToList().IndexOf(formatId);
        var trained = model.FormatChannels is { } n && index >= 0 ? n[index] : 0;
        var inputs = new OwnerModelAInputs(freeze.Row.Id, version.Row.Id, table.NearCount, table.Refits, now);
        return OwnerPredictionRow.Build(channelRowId, OwnerPredictionKind.A, version.Row.Id, formatId, length, range.Estimate,
            range.Low, range.High, trained, null, null, epoch, freeze.Settings.At(freeze.Settings.HeadlineLevel),
            ModelJson.Write(inputs), source.OwnerSourceFor());
    }
}
