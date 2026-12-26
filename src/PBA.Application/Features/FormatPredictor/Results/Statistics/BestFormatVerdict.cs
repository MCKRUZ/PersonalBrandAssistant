namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// The naming rule's answer. Leader is the format with the highest headline mean, named only when Reason is
/// null. LeaderProbability is the smallest share of draws in which it beats one other format; the worst-case
/// figure is the same with every format's missing channels counted as failures.
/// </summary>
public sealed record BestFormatVerdict(int? Leader, NoBestFormatReason? Reason, double LeaderProbability,
    double WorstCaseLeaderProbability)
{
    public bool Named => Reason is null && Leader is not null;
}
