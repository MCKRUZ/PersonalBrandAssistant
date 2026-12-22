using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Domain.Enums.EnrolmentRule;
using static PBA.Domain.Enums.RuleResult;

namespace PBA.Application.Tests.FormatPredictor;

// These rules decide who joins the sample. They must match what the owner agreed exactly, record a result
// for every rule on every decision, and be unable to see view counts at all.
public class EnrolmentRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly EnrolmentThresholds Defaults = new(25000, 120, 3, 10, 50, 365);

    private static EnrolmentFacts Facts(
        long? subscribers = 100, long videoCount = 5, int? firstUploadDaysAgo = null, long? uploads = null,
        bool complete = true, bool firstEvaluation = true, int stratumEnrolled = 0, int accountDaysAgo = 60,
        int firstFoundDaysAgo = 1, DateTimeOffset? firstUploadAt = null) => new(
        Now.AddDays(-accountDaysAgo), subscribers, videoCount,
        firstUploadAt ?? (firstUploadDaysAgo is { } d ? Now.AddDays(-d) : null), uploads, complete,
        firstEvaluation, stratumEnrolled, Now.AddDays(-firstFoundDaysAgo));

    private static EnrolmentVerdict Evaluate(EnrolmentFacts facts) => EnrolmentRules.Evaluate(facts, Defaults, Now);

    private static void AssertReasons(EnrolmentVerdict verdict, params RuleResult[] expected) =>
        Assert.Equal(EnrolmentRules.EvaluationOrder.Zip(expected, (r, e) => new EnrolmentReasonResult(r, e)), verdict.Reasons);

    public static TheoryData<string, EnrolmentFacts, RuleResult[]> CheapFailures => new()
    {
        { "hidden", Facts(subscribers: null), [Failed, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated] },
        { "over cap", Facts(subscribers: 25000), [Passed, Failed, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated] },
        { "too many videos", Facts(videoCount: 501), [Passed, Passed, Failed, NotEvaluated, NotEvaluated, NotEvaluated] },
        { "stratum full", Facts(stratumEnrolled: 50), [Passed, Passed, Passed, Failed, NotEvaluated, NotEvaluated] },
    };

    [Theory]
    [MemberData(nameof(CheapFailures))]
    public void Evaluate_CheapRuleFails_NoHistoryNeeded_RestNotEvaluated(string name, EnrolmentFacts facts, RuleResult[] expected)
    {
        var verdict = Evaluate(facts);

        Assert.True(verdict.Outcome == EnrolmentOutcome.Rejected, name);
        Assert.False(verdict.NeedsUploadHistory);
        AssertReasons(verdict, expected);
    }

    [Fact]
    public void Evaluate_VideoCountOverPagingCap_AgeUndeterminableWithoutPaging()
    {
        var over = Evaluate(Facts(videoCount: 10 * 50 + 1));
        Assert.Equal(EnrolmentOutcome.Rejected, over.Outcome);
        Assert.Equal(EnrolmentRejectionLabel.AgeUndeterminable, EnrolmentRejectionLabel.Of(over.Outcome!.Value, over.Reasons));

        var atCap = Evaluate(Facts(videoCount: 10 * 50));
        Assert.True(atCap.NeedsUploadHistory);
    }

    [Fact]
    public void Evaluate_AllPass_Enrolled_AgeRecorded()
    {
        var verdict = Evaluate(Facts(firstUploadDaysAgo: 30, uploads: 5));

        Assert.Equal(EnrolmentOutcome.Enrolled, verdict.Outcome);
        Assert.Equal(30, verdict.AgeDays);
        AssertReasons(verdict, Passed, Passed, Passed, Passed, Passed, Passed);
    }

    [Fact]
    public void Evaluate_TwoUploads_Deferred()
    {
        var verdict = Evaluate(Facts(firstUploadDaysAgo: 10, uploads: 2));

        Assert.Equal(EnrolmentOutcome.Deferred, verdict.Outcome);
        AssertReasons(verdict, Passed, Passed, Passed, Passed, Passed, Failed);
    }

    [Fact]
    public void Evaluate_Deferred_Past120Days_NeverReachedMinimumUploads()
    {
        var verdict = Evaluate(Facts(firstUploadDaysAgo: 120, uploads: 2, firstEvaluation: false));

        Assert.Equal(EnrolmentOutcome.Rejected, verdict.Outcome);
        AssertReasons(verdict, Passed, NotEvaluated, Passed, Passed, Failed, Failed);
        Assert.Equal(EnrolmentRejectionLabel.NeverReachedMinimumUploads, EnrolmentRejectionLabel.Of(verdict.Outcome!.Value, verdict.Reasons));
    }

    [Fact]
    public void Evaluate_FirstSightPast120DaysWithTwoUploads_TooOldNotNeverReached()
    {
        var verdict = Evaluate(Facts(firstUploadDaysAgo: 200, uploads: 2));

        Assert.Equal(EnrolmentOutcome.Rejected, verdict.Outcome);
        AssertReasons(verdict, Passed, Passed, Passed, Passed, Failed, NotEvaluated);
        Assert.Equal(EnrolmentRejectionLabel.TooOld, EnrolmentRejectionLabel.Of(verdict.Outcome!.Value, verdict.Reasons));
    }

    [Fact]
    public void Evaluate_DeferredChannelGrewPast25000_NotRejectedForSize()
    {
        var verdict = Evaluate(Facts(subscribers: 80000, firstUploadDaysAgo: 30, uploads: 4, firstEvaluation: false));

        Assert.Equal(EnrolmentOutcome.Enrolled, verdict.Outcome);
        AssertReasons(verdict, Passed, NotEvaluated, Passed, Passed, Passed, Passed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Evaluate_HiddenSubscribers_Rejected(bool firstEvaluation)
    {
        var verdict = Evaluate(Facts(subscribers: null, firstEvaluation: firstEvaluation));

        Assert.Equal(EnrolmentOutcome.Rejected, verdict.Outcome);
        AssertReasons(verdict, Failed, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated);
    }

    [Fact]
    public void Evaluate_OldAccountNewFirstUpload_EnrolledAndFlaggedReused()
    {
        var firstUpload = Now.AddDays(-20);
        var reused = EnrolmentRules.Evaluate(Facts(uploads: 4, firstUploadAt: firstUpload) with
        {
            AccountCreatedAt = firstUpload.AddDays(-400),
        }, Defaults, Now);
        var exactGap = EnrolmentRules.Evaluate(Facts(uploads: 4, firstUploadAt: firstUpload) with
        {
            AccountCreatedAt = firstUpload.AddDays(-365),
        }, Defaults, Now);

        Assert.Equal(EnrolmentOutcome.Enrolled, reused.Outcome);
        Assert.True(reused.ReusedAccount);
        Assert.False(exactGap.ReusedAccount);
    }

    [Fact]
    public void Evaluate_YoungAccount_StillNeedsHistory_FirstUploadKnownWhenEnrolled()
    {
        var provisional = Evaluate(Facts(accountDaysAgo: 10));
        Assert.True(provisional.NeedsUploadHistory);
        Assert.Null(provisional.Outcome);
        AssertReasons(provisional, Passed, Passed, Passed, Passed, NotEvaluated, NotEvaluated);

        var final = Evaluate(Facts(accountDaysAgo: 10, firstUploadDaysAgo: 8, uploads: 3));
        Assert.Equal(EnrolmentOutcome.Enrolled, final.Outcome);
        Assert.Equal(8, final.AgeDays);
    }

    [Fact]
    public void Evaluate_Boundaries_119And120Days_24999And25000Subs()
    {
        Assert.Equal(EnrolmentOutcome.Enrolled, Evaluate(Facts(firstUploadDaysAgo: 119, uploads: 3)).Outcome);
        Assert.Equal(EnrolmentOutcome.Enrolled,
            Evaluate(Facts(uploads: 3, firstUploadAt: Now.AddDays(-119).AddHours(-23))).Outcome);
        Assert.Equal(EnrolmentOutcome.Rejected, Evaluate(Facts(firstUploadDaysAgo: 120, uploads: 3)).Outcome);
        Assert.True(Evaluate(Facts(subscribers: 24999)).NeedsUploadHistory);
        Assert.Equal(EnrolmentOutcome.Rejected, Evaluate(Facts(subscribers: 25000)).Outcome);
    }

    [Fact]
    public void Evaluate_IncompleteHistory_AgeUndeterminable()
    {
        var verdict = Evaluate(Facts(firstUploadDaysAgo: 30, uploads: 500, complete: false));

        Assert.Equal(EnrolmentOutcome.Rejected, verdict.Outcome);
        AssertReasons(verdict, Passed, Passed, Failed, NotEvaluated, NotEvaluated, NotEvaluated);
    }

    [Fact]
    public void Evaluate_NoPublicUploads_AgeFromFirstFound()
    {
        Assert.Equal(EnrolmentOutcome.Deferred, Evaluate(Facts(uploads: 0, firstFoundDaysAgo: 10)).Outcome);

        var stale = Evaluate(Facts(uploads: 0, firstFoundDaysAgo: 120, firstEvaluation: false));
        Assert.Equal(EnrolmentRejectionLabel.NeverReachedMinimumUploads, EnrolmentRejectionLabel.Of(stale.Outcome!.Value, stale.Reasons));
    }

    [Fact]
    public void Evaluate_EveryRuleHasAResult()
    {
        EnrolmentFacts[] samples =
        [
            Facts(subscribers: null), Facts(subscribers: 25000), Facts(videoCount: 501), Facts(stratumEnrolled: 50),
            Facts(), Facts(firstUploadDaysAgo: 30, uploads: 5), Facts(firstUploadDaysAgo: 10, uploads: 2),
            Facts(firstUploadDaysAgo: 200, uploads: 2), Facts(firstUploadDaysAgo: 120, uploads: 2, firstEvaluation: false),
            Facts(uploads: 9, complete: false), Facts(uploads: 0),
        ];

        Assert.All(samples.Select(Evaluate).Select(v => v.Reasons).Append(EnrolmentRules.AllNotEvaluated()),
            reasons => Assert.Equal(Enum.GetValues<EnrolmentRule>().Order(), reasons.Select(r => r.Rule).Order()));
    }

    [Fact]
    public void EnrolmentFacts_HasNoViewCarryingField()
    {
        Type[] allowed = [typeof(DateTimeOffset), typeof(DateTimeOffset?), typeof(long), typeof(long?), typeof(int), typeof(bool)];
        var properties = typeof(EnrolmentFacts).GetProperties();

        Assert.DoesNotContain(properties, p => p.Name.Contains("view", StringComparison.OrdinalIgnoreCase));
        Assert.All(properties, p => Assert.Contains(p.PropertyType, allowed));
        Assert.Equal(
            ["AccountCreatedAt", "FirstFoundAt", "FirstUploadAt", "IsFirstEvaluation", "PublicUploadsSeen",
             "StratumEnrolledCount", "Subscribers", "UploadHistoryComplete", "VideoCount"],
            properties.Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    public static TheoryData<EnrolmentOutcome, RuleResult[], string?> LabelShapes => new()
    {
        { EnrolmentOutcome.Rejected, [Failed, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated], EnrolmentRejectionLabel.SubscribersHidden },
        { EnrolmentOutcome.Rejected, [Passed, Failed, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated], EnrolmentRejectionLabel.OverSubscriberCap },
        { EnrolmentOutcome.Rejected, [Passed, Passed, Failed, NotEvaluated, NotEvaluated, NotEvaluated], EnrolmentRejectionLabel.AgeUndeterminable },
        { EnrolmentOutcome.Rejected, [Passed, Passed, Passed, Failed, NotEvaluated, NotEvaluated], EnrolmentRejectionLabel.StratumFull },
        { EnrolmentOutcome.Rejected, [Passed, NotEvaluated, Passed, Passed, Failed, Failed], EnrolmentRejectionLabel.NeverReachedMinimumUploads },
        { EnrolmentOutcome.Rejected, [Passed, Passed, Passed, Passed, Failed, NotEvaluated], EnrolmentRejectionLabel.TooOld },
        { EnrolmentOutcome.Rejected, [Passed, NotEvaluated, Passed, Passed, Failed, Passed], EnrolmentRejectionLabel.TooOld },
        { EnrolmentOutcome.Rejected, [NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated], EnrolmentRejectionLabel.EvaluationError },
        // A rejection the rules cannot produce has no label, so the status report shows it as Unclassified
        // instead of hiding a data slip among real evaluation errors.
        { EnrolmentOutcome.Rejected, [Passed, Passed, Passed, Passed, Passed, Failed], null },
        { EnrolmentOutcome.Enrolled, [Passed, Passed, Passed, Passed, Passed, Passed], null },
        { EnrolmentOutcome.Deferred, [Passed, Passed, Passed, Passed, Passed, Failed], null },
        { EnrolmentOutcome.Vanished, [NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated, NotEvaluated], null },
    };

    [Theory]
    [MemberData(nameof(LabelShapes))]
    public void RejectionLabel_EachShape_MapsToItsLabel(EnrolmentOutcome outcome, RuleResult[] results, string? label)
    {
        var reasons = EnrolmentRules.EvaluationOrder.Zip(results, (r, e) => new EnrolmentReasonResult(r, e)).ToList();

        Assert.Equal(label, EnrolmentRejectionLabel.Of(outcome, reasons));
    }
}
