using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// Plan 4.8: the secondary view by our own tags. Labels count only from a labeller version whose check passed; on
/// synthetic data the gate is always NotOnRealData, so the view shows there under the fixture banner. A channel's
/// tag comes from ChannelFormatRule, the slice 4 rule the status page uses.
/// </summary>
public static class LabelledViewBuilder
{
    public const int Seed = 56;

    public static LabelledViewDto Build(IReadOnlyList<JudgedChannel> enrolled, IReadOnlyList<FormatDefinition> formats,
        LoadedLabels labels, bool synthetic, int draws)
    {
        var version = labels.LabellerVersion;
        var gate = labels.Record?.CheckGate;
        var withheld = labels.Record is null ? $"No labels from labeller version {version} on this data yet."
            : !synthetic && gate != LabelCheckGate.Passed
                ? $"Labeller version {version}'s hand-check hasn't passed (gate: {gate?.ToString() ?? "not run"}), so its labels aren't used."
                : null;
        if (withheld is not null)
        {
            return new LabelledViewDto(false, withheld, version, gate, ResultsWording.LabelledCaveat, [], []);
        }

        var tagged = enrolled.Select(c => (Channel: c, Tag: ChannelFormatRule.Assign([.. labels.ByChannel[c.Channel.Id]]))).ToList();
        var agreement = formats.Select(f =>
        {
            var mine = tagged.Where(t => t.Channel.Channel.FormatId == f.Id).ToList();
            var same = mine.Count(t => t.Tag.Kind == ChannelFormatKind.Assigned && t.Tag.FormatId == f.Id);
            var other = mine.Count(t => t.Tag.Kind == ChannelFormatKind.Assigned && t.Tag.FormatId != f.Id);
            return new LabelAgreementRowDto(f.Id, f.Key, same, other, mine.Count(t => t.Tag.Kind == ChannelFormatKind.Mixed),
                mine.Count(t => t.Tag.Kind == ChannelFormatKind.None), mine.Count(t => t.Tag.Kind == ChannelFormatKind.TooFewLabels),
                same + other == 0 ? null : same / (double)(same + other));
        }).ToList();

        return new LabelledViewDto(true, null, version, gate, ResultsWording.LabelledCaveat, agreement, Rows(tagged, formats, draws));
    }

    private static IReadOnlyList<LabelledRateRowDto> Rows(IReadOnlyList<(JudgedChannel Channel, ChannelFormat Tag)> tagged,
        IReadOnlyList<FormatDefinition> formats, int draws)
    {
        var groups = formats.Select(f => (Format: f, Results: (IReadOnlyList<ChannelResult>)[.. tagged
                .Where(t => t.Tag.Kind == ChannelFormatKind.Assigned && t.Tag.FormatId == f.Id).Select(t => t.Channel.Result!)]))
            .ToList();
        var fitted = groups.Where(g => RateCounting.Count(g.Results, RateWay.Headline).Channels > 0).ToList();
        var fit = fitted.Count == 0 ? null
            : B1Estimator.Fit([.. fitted.Select(g => RateCounting.Count(g.Results, RateWay.Headline))], draws, Seed);
        return [.. groups.Select(g =>
            {
                var i = fitted.IndexOf(g);
                var rate = fit is not null && i >= 0
                    ? RateCounting.Rate(g.Results, RateWay.Headline, fit.Range(i), pooled: true)
                    : RateCounting.Unpooled(g.Results, RateWay.Headline);
                return new LabelledRateRowDto(g.Format.Id, g.Format.Key, g.Format.Name, rate);
            })
            .OrderByDescending(r => r.Headline.Pooled).ThenByDescending(r => r.Headline.Estimate)];
    }
}
