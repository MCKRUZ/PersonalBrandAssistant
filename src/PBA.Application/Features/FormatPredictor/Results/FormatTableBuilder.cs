using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Application.Features.FormatPredictor.Results;

public sealed record FormatTable(
    ThreeWaysDto B0, IReadOnlyList<FormatRowDto> Rows, SpreadTestDto Spread, VerdictDto Verdict, ChangeOurMindsDto ChangeOurMinds);

/// <summary>
/// B0, each format's three ways, the spread test, the verdict and the change-our-minds figures (plan 4.2 to 4.6).
/// A format joins the fit only when it has a channel in that way's rate; one without is shown unpooled, sorted
/// last, and can't be named. Seeds are fixed, so the same data gives the same page on every request.
/// </summary>
public static class FormatTableBuilder
{
    public const int HeadlineSeed = 51;
    public const int OptimisticSeed = 52;
    public const int WorstCaseSeed = 53;
    public const int SpreadSeed = 54;
    public const int LoseNameSeed = 55;

    private sealed record Group(FormatDefinition Format, IReadOnlyList<JudgedChannel> Channels, IReadOnlyList<ChannelResult> Results);

    public static FormatTable Build(IReadOnlyList<JudgedChannel> enrolled, IReadOnlyList<FormatDefinition> formats,
        ResultsSettingsView r, long level, long headlineLevel, bool isHeadlineView, bool isDefaultEpoch)
    {
        var all = enrolled.Select(c => c.Result!).ToList();
        var b0 = new ThreeWaysDto(RateCounting.Unpooled(all, RateWay.Headline), RateCounting.Unpooled(all, RateWay.Optimistic),
            RateCounting.Unpooled(all, RateWay.WorstCase));
        var groups = formats.Select(f =>
        {
            var mine = enrolled.Where(c => c.Channel.FormatId == f.Id).ToList();
            return new Group(f, mine, [.. mine.Select(c => c.Result!)]);
        }).ToList();

        var fitted = groups.Where(g => RateCounting.Count(g.Results, RateWay.Headline).Channels > 0).ToList();
        var optimistic = groups.Where(g => RateCounting.Count(g.Results, RateWay.Optimistic).Channels > 0).ToList();
        var headlineFit = Fit(fitted, RateWay.Headline, r.Draws, HeadlineSeed);
        var worstFit = Fit(fitted, RateWay.WorstCase, r.Draws, WorstCaseSeed);
        var optimisticFit = Fit(optimistic, RateWay.Optimistic, r.Draws, OptimisticSeed);

        // The headline view is the headline level on the default epoch: the spread test, naming a format and "no
        // good bet" all belong to it alone (plan 4.4, 4.5, Q22), so no other view can be shopped for a verdict. Each
        // also needs two formats with results: one format alone is best by default and "every format" would mean it.
        var headlineView = isHeadlineView && isDefaultEpoch;
        var compared = fitted.Count >= 2;
        var spread = headlineView && compared
            ? SpreadTest.Run(headlineFit!.Grid, Counts(fitted, RateWay.Headline), r.BootstrapRuns, SpreadSeed)
            : new SpreadTestResult(0, 1, 0, Skipped: true);
        var decision = headlineFit is null
            ? new BestFormatVerdict(null, NoBestFormatReason.TooFewFormats, 0, 0)
            : BestFormatRule.Decide(headlineFit, worstFit!, spread, isHeadlineView, isDefaultEpoch, r.SpreadTestAlpha,
                r.BestFormatProbability);
        var noGoodBet = headlineView && compared
            && BestFormatRule.NoGoodBet(fitted.Select((_, i) => headlineFit!.Range(i)), r.GoodBetThreshold);

        var fallback = b0.Headline.RawShare ?? r.GoodBetThreshold;
        var rows = groups.Select(g => Row(g, fitted.IndexOf(g), optimistic.IndexOf(g), compared, headlineFit, optimisticFit, worstFit,
                b0.Headline.Estimate, fallback, level))
            .OrderByDescending(row => row.Rates.Headline.Pooled)
            .ThenByDescending(row => row.Rates.Headline.Estimate)
            .ThenBy(row => row.Key, StringComparer.Ordinal)
            .ToList();

        var (verdict, named) = Verdict(decision, noGoodBet, fitted, r, headlineLevel);
        return new FormatTable(b0, rows, new SpreadTestDto(spread.Statistic, spread.P, spread.Runs, spread.Skipped,
            spread.Detected(r.SpreadTestAlpha), r.SpreadTestAlpha), verdict, ChangeMinds(named, decision, headlineFit, b0, r));
    }

    // Only a named leader is reported as best, and never beside "no good bet"; the top format by mean is not a winner
    // the rule refused to name.
    private static (VerdictDto Verdict, bool Named) Verdict(BestFormatVerdict decision, bool noGoodBet,
        IReadOnlyList<Group> fitted, ResultsSettingsView r, long headlineLevel)
    {
        var named = decision.Named && !noGoodBet;
        var leader = named ? fitted[decision.Leader!.Value].Format : null;
        var kind = noGoodBet ? VerdictKinds.NoGoodBet : named ? VerdictKinds.Named : VerdictKinds.CannotTell;
        return (new VerdictDto(kind, leader?.Id, leader?.Name, decision.Reason, decision.LeaderProbability,
            decision.WorstCaseLeaderProbability, noGoodBet, r.GoodBetThreshold,
            ResultsWording.Verdict(kind, leader?.Name, decision, r.GoodBetThreshold, headlineLevel)), named);
    }

    private static IReadOnlyList<FormatCount> Counts(IEnumerable<Group> groups, RateWay way) =>
        [.. groups.Select(g => RateCounting.Count(g.Results, way))];

    private static B1Fit? Fit(IReadOnlyList<Group> groups, RateWay way, int draws, int seed) =>
        groups.Count == 0 ? null : B1Estimator.Fit(Counts(groups, way), draws, seed);

    private static FormatRowDto Row(Group g, int fi, int oi, bool compared, B1Fit? headline, B1Fit? optimistic, B1Fit? worst, double b0Estimate,
        double fallback, long level)
    {
        RateDto Way(B1Fit? fit, int index, RateWay way) => fit is not null && index >= 0
            ? RateCounting.Rate(g.Results, way, fit.Range(index), pooled: true)
            : RateCounting.Unpooled(g.Results, way);

        var rates = new ThreeWaysDto(Way(headline, fi, RateWay.Headline), Way(optimistic, oi, RateWay.Optimistic),
            Way(worst, fi, RateWay.WorstCase));
        var ages = g.Channels.Select(c => c.Channel.AgeAtEnrolmentDays).OfType<int>().Order().ToList();
        var f = g.Format;
        return new FormatRowDto(f.Id, f.Key, f.Name, f.ExpectedLength, f.IsActive, f.AiFeasibility, f.WorkPerVideo, f.RatingStatus,
            rates, fi >= 0 ? headline!.ProbabilityAbove(fi, b0Estimate) : 0, compared && fi >= 0 ? headline!.ProbabilityBest(fi) : null,
            ChangeOurMinds.ChannelsToSettle(RateCounting.Count(g.Results, RateWay.Headline), fallback),
            ages.Count == 0 ? null : ages[(ages.Count - 1) / 2], ResultsWording.FormatSentence(rates.Headline, level));
    }

    private static ChangeOurMindsDto ChangeMinds(bool named, BestFormatVerdict decision, B1Fit? headline, ThreeWaysDto b0,
        ResultsSettingsView r)
    {
        if (named)
        {
            return new ChangeOurMindsDto(
                ChangeOurMinds.FailuresToLoseName(headline!, decision.Leader!.Value, r.BestFormatProbability, LoseNameSeed), null,
                [ResultsWording.GridHeldFixed]);
        }

        var rate = b0.Headline.N > 0 ? b0.Headline.Estimate : r.GoodBetThreshold;
        return new ChangeOurMindsDto(null, ChangeOurMinds.ChannelsToCompareTwo(rate), [ResultsWording.CompareTwoNote]);
    }
}
