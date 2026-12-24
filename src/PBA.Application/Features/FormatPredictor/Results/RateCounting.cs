using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Results.Statistics;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>Headline; optimistic (quitters left out, Q8); worst case (missing channels counted as failures).</summary>
public enum RateWay
{
    Headline,
    Optimistic,
    WorstCase,
}

/// <summary>Which results each way counts, and the RateDto for a group of results. Every channel a way leaves out
/// is listed under its reason, zero counts included, so the reader sees every denominator.</summary>
public static class RateCounting
{
    public const string MissingReason = "Missing results";
    public const string PoorlyWatchedReason = "Poorly watched";
    public const string CrossedReason = "Crossed a view-count change";
    public const string OverdueReason = "Overdue";
    public const string StillRunningReason = "Still running";
    public const string QuittersReason = "Quitters (fewer than 3 uploads)";

    public static IReadOnlyList<ChannelResult> InRate(IEnumerable<ChannelResult> results, RateWay way) => [.. results.Where(r =>
        r.Outcome is ChannelOutcome.Success or ChannelOutcome.Failure
            ? way != RateWay.Optimistic || !r.IsQuitter
            : way == RateWay.WorstCase && r.Outcome == ChannelOutcome.Missing)];

    public static FormatCount Count(IEnumerable<ChannelResult> results, RateWay way)
    {
        var inRate = InRate(results, way);
        return new FormatCount(inRate.Count(r => r.Outcome == ChannelOutcome.Success), inRate.Count);
    }

    /// <summary>Range is the pooled range for a fitted format row, otherwise the Jeffreys range of the counts.</summary>
    public static RateDto Rate(IReadOnlyList<ChannelResult> results, RateWay way, RateRange range, bool pooled)
    {
        var inRate = InRate(results, way);
        var successes = inRate.Where(r => r.Outcome == ChannelOutcome.Success).ToList();
        return new RateDto(range.Estimate, range.Low, range.High,
            inRate.Count == 0 ? null : successes.Count / (double)inRate.Count, inRate.Count, successes.Count,
            inRate.Count - successes.Count, inRate.Count(r => r.IsQuitter), successes.Count(r => r.IsQuitter),
            Exclusions(results, way), pooled);
    }

    public static RateDto Unpooled(IReadOnlyList<ChannelResult> results, RateWay way)
    {
        var count = Count(results, way);
        return Rate(results, way, Jeffreys.Interval(count.Successes, count.Channels), pooled: false);
    }

    private static IReadOnlyList<ExclusionDto> Exclusions(IReadOnlyList<ChannelResult> results, RateWay way)
    {
        int Of(ChannelOutcome o) => results.Count(r => r.Outcome == o);
        var list = new List<ExclusionDto>();
        if (way != RateWay.WorstCase)
        {
            list.Add(new ExclusionDto(MissingReason, Of(ChannelOutcome.Missing)));
        }

        list.Add(new ExclusionDto(PoorlyWatchedReason, Of(ChannelOutcome.PoorlyWatched)));
        list.Add(new ExclusionDto(CrossedReason, Of(ChannelOutcome.CrossedViewCountChange)));
        list.Add(new ExclusionDto(OverdueReason, Of(ChannelOutcome.Overdue)));
        list.Add(new ExclusionDto(StillRunningReason, Of(ChannelOutcome.StillRunning)));
        if (way == RateWay.Optimistic)
        {
            list.Add(new ExclusionDto(QuittersReason,
                results.Count(r => r.IsQuitter && r.Outcome is ChannelOutcome.Success or ChannelOutcome.Failure)));
        }

        return list;
    }
}
