using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Enrolment;

/// <summary>
/// The owner-agreed enrolment rules, as a pure function, applied once at first sight (owner decision Q23).
/// Cheap rules (from channels.list and PBA's own counts) run first and short-circuit; the age rule runs only
/// once the upload history is supplied. Posting is observed after enrolment, never required for it.
/// "Days" are whole elapsed 24-hour periods in UTC. The clock is a parameter, so verdicts are deterministic.
/// </summary>
public static class EnrolmentRules
{
    /// <summary>YouTube playlistItems maxResults.</summary>
    public const int UploadsPerPage = 50;

    /// <summary>The shortest span a posting pace is measured over.</summary>
    public const double MinimumPaceWeeks = 2;

    /// <summary>The fixed evaluation and reporting order. Not enum order: a hidden count can't be compared.</summary>
    public static IReadOnlyList<EnrolmentRule> EvaluationOrder { get; } = Array.AsReadOnly(
    [
        EnrolmentRule.SubscribersVisible, EnrolmentRule.Subscribers, EnrolmentRule.UploadHistoryAffordable,
        EnrolmentRule.StratumCapacity, EnrolmentRule.Age,
    ]);

    public static EnrolmentVerdict Evaluate(EnrolmentFacts facts, EnrolmentThresholds thresholds, DateTimeOffset now)
    {
        var results = EvaluationOrder.ToDictionary(r => r, _ => RuleResult.NotEvaluated);
        foreach (var (rule, failed) in CheapRules(facts, thresholds))
        {
            results[rule] = failed ? RuleResult.Failed : RuleResult.Passed;
            if (failed)
            {
                return new EnrolmentVerdict(EnrolmentOutcome.Rejected, Reasons(results), null, false, false);
            }
        }

        if (facts.PublicUploadsSeen is not { } uploads)
        {
            return new EnrolmentVerdict(null, Reasons(results), null, false, true);
        }

        return EvaluateHistory(facts, thresholds, now, uploads, results);
    }

    /// <summary>Reasons for decisions no rule produced: every rule NotEvaluated (EvaluationError and Vanished).</summary>
    public static IReadOnlyList<EnrolmentReasonResult> AllNotEvaluated() =>
        [.. EvaluationOrder.Select(r => new EnrolmentReasonResult(r, RuleResult.NotEvaluated))];

    internal static int WholeDays(DateTimeOffset from, DateTimeOffset to) =>
        (int)((to - from).Ticks / TimeSpan.TicksPerDay);

    // Format full is still a cheap rule, so a full format costs no history read.
    private static IEnumerable<(EnrolmentRule Rule, bool Failed)> CheapRules(EnrolmentFacts f, EnrolmentThresholds t)
    {
        yield return (EnrolmentRule.SubscribersVisible, f.Subscribers is null);
        yield return (EnrolmentRule.Subscribers, f.Subscribers >= t.SubscriberCapAtFirstSight);

        var tooManyToPage = f.VideoCount > (long)t.MaxUploadPages * UploadsPerPage;
        yield return (EnrolmentRule.UploadHistoryAffordable,
            tooManyToPage || (f.PublicUploadsSeen is not null && !f.UploadHistoryComplete));
        yield return (EnrolmentRule.StratumCapacity, f.StratumEnrolledCount >= t.StratumTarget);
    }

    private static EnrolmentVerdict EvaluateHistory(EnrolmentFacts f, EnrolmentThresholds t, DateTimeOffset now,
        long uploads, Dictionary<EnrolmentRule, RuleResult> results)
    {
        var ageDays = WholeDays(f.FirstUploadAt ?? f.FirstFoundAt, now);
        var reused = f.FirstUploadAt is { } first && WholeDays(f.AccountCreatedAt, first) > t.ReusedAccountGapDays;
        var ageFailed = ageDays >= t.MaxAgeDays;
        results[EnrolmentRule.Age] = ageFailed ? RuleResult.Failed : RuleResult.Passed;
        return ageFailed
            ? new EnrolmentVerdict(EnrolmentOutcome.Rejected, Reasons(results), ageDays, reused, false)
            : new EnrolmentVerdict(EnrolmentOutcome.Enrolled, Reasons(results), ageDays, reused, false,
                uploads, UploadsPerWeek(uploads, f.FirstUploadAt, now));
    }

    // Spread over at least MinimumPaceWeeks, so a brand-new channel isn't read as posting many videos a week.
    internal static double UploadsPerWeek(long uploads, DateTimeOffset? firstUploadAt, DateTimeOffset now)
    {
        if (uploads == 0 || firstUploadAt is not { } first)
        {
            return 0;
        }

        var weeks = Math.Max(MinimumPaceWeeks, (now - first).TotalDays / 7);
        return uploads / weeks;
    }

    private static IReadOnlyList<EnrolmentReasonResult> Reasons(Dictionary<EnrolmentRule, RuleResult> results) =>
        [.. EvaluationOrder.Select(r => new EnrolmentReasonResult(r, results[r]))];
}
