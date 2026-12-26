namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// Naming a best format, or none (slice 5 plan 4.5, owner decisions Q19 and Q22). A format is named only on
/// the pre-set headline view and the default epoch, when the spread test detects a difference, when it beats
/// every other format in at least BestFormatProbability of draws, and when it still does with every format's
/// missing channels counted as failures. Comparing only with the runner-up is not enough: a lower-ranked
/// format with few channels has a wide range and can beat the leader more often.
/// </summary>
public static class BestFormatRule
{
    public static BestFormatVerdict Decide(B1Fit headline, B1Fit worstCase, SpreadTestResult spread,
        bool isHeadlineView, bool isDefaultEpoch, double spreadTestAlpha, double bestFormatProbability)
    {
        if (headline.Formats != worstCase.Formats)
        {
            throw new ArgumentException("The worst case must cover the same formats as the headline.", nameof(worstCase));
        }

        if (headline.Formats < 2)
        {
            return new BestFormatVerdict(null, NoBestFormatReason.TooFewFormats, 0, 0);
        }

        var leader = headline.Leader();
        var probability = headline.BeatsEveryOther(leader);
        var worst = worstCase.BeatsEveryOther(leader);
        NoBestFormatReason? reason = !isHeadlineView ? NoBestFormatReason.NotHeadlineView
            : !isDefaultEpoch ? NoBestFormatReason.NotDefaultEpoch
            : !spread.Detected(spreadTestAlpha) ? NoBestFormatReason.NoDetectableDifference
            : probability < bestFormatProbability ? NoBestFormatReason.NotClearlyAhead
            : worst < bestFormatProbability ? NoBestFormatReason.WinsOnlyOnMissingResults
            : null;
        return new BestFormatVerdict(leader, reason, probability, worst);
    }

    /// <summary>"No format is a good bet" (Q22): every format's headline upper bound is below the threshold.</summary>
    public static bool NoGoodBet(IEnumerable<RateRange> headlineRanges, double goodBetThreshold)
    {
        var ranges = headlineRanges.ToList();
        return ranges.Count > 0 && ranges.All(r => r.High < goodBetThreshold);
    }
}
