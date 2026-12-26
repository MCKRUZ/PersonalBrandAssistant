using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Owner;

/// <summary>
/// The Q49 summary at the headline level: for B1, and Model A where it was predicted, the average Brier score over the
/// channels where both it and B0 were scored, beside B0's average on those same channels, so neither is compared on
/// easier channels. The worst-case average counts every channel with a score, unscorable ones as failures. Null below
/// <see cref="OwnerSummaryDto.MinChannels"/> scored channels.
/// </summary>
public static class OwnerSummary
{
    public static OwnerSummaryDto? Build(IReadOnlyList<OwnerChannelDto> channels, long level)
    {
        OwnerScoreDto? At(OwnerChannelDto c, OwnerPredictionKind kind) =>
            c.Predictions.FirstOrDefault(p => p.Level == level && p.Kind == kind.ToString())?.Score;

        var scored = channels.Count(c => At(c, OwnerPredictionKind.B0)?.Scored == true);
        if (scored < OwnerSummaryDto.MinChannels)
        {
            return null;
        }

        var models = new[] { OwnerPredictionKind.B1, OwnerPredictionKind.A }.Select(kind =>
        {
            var pairs = channels.Select(c => (Model: At(c, kind), B0: At(c, OwnerPredictionKind.B0)))
                .Where(x => x.Model?.Scored == true && x.B0?.Scored == true).ToList();
            var withScore = channels.Select(c => At(c, kind)).OfType<OwnerScoreDto>().ToList();
            return pairs.Count < OwnerSummaryDto.MinChannels
                ? null
                : new OwnerModelSummaryDto(kind.ToString(), pairs.Count, pairs.Average(x => x.Model!.Brier!.Value),
                    pairs.Average(x => x.B0!.Brier!.Value), withScore.Average(x => x.WorstCaseBrier));
        }).OfType<OwnerModelSummaryDto>().ToList();

        return new OwnerSummaryDto(level, scored, models, OwnerWording.Summary(scored, OwnerSummaryDto.MinChannels));
    }
}
