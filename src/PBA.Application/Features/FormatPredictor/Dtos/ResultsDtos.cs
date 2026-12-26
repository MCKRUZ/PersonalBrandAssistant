using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Dtos;

/// <summary>
/// The results page for one level and one view-count epoch, computed on request. Every rate is our own figure
/// (Source "ours"), never YouTube's. Formats are sorted by headline estimate, highest first.
/// </summary>
public sealed record FormatPredictorResultsDto(
    string Wording, bool Synthetic, long Level, bool IsHeadlineView, DateOnly? Epoch, IReadOnlyList<EpochOptionDto> Epochs,
    IReadOnlyList<long> Levels, FunnelDto Funnel, ThreeWaysDto B0, IReadOnlyList<FormatRowDto> Formats,
    SpreadTestDto Spread, VerdictDto Verdict, ChangeOurMindsDto ChangeOurMinds, IReadOnlyList<SplitDto> Splits,
    LabelledViewDto Labelled, string RetentionNote, IReadOnlyList<string> Limits, DateTimeOffset ComputedAt);

/// <summary>An epoch the page can show. Resolved counts the channels in its headline rate; the default is the
/// epoch with the most.</summary>
public sealed record EpochOptionDto(DateOnly? StartedOn, int Resolved, bool IsDefault);

/// <summary>Headline; optimistic (quitters left out, Q8); worst case (missing channels counted as failures).</summary>
public sealed record ThreeWaysDto(RateDto Headline, RateDto Optimistic, RateDto WorstCase);

/// <summary>
/// One rate with its denominator. N is the channels in it and Successes + Failures = N. Quitters counts the
/// channels among N that posted fewer than 3 uploads; QuitterSuccesses counts those among Successes. Estimate is
/// the pooled mean when Pooled (a format row in the fit) and the Jeffreys centre otherwise, including a format
/// with no channels in this way. RawShare is Successes / N, null when N is 0. Low and High bound the 90% range.
/// </summary>
public sealed record RateDto(
    double Estimate, double Low, double High, double? RawShare, int N, int Successes, int Failures, int Quitters,
    int QuitterSuccesses, IReadOnlyList<ExclusionDto> Exclusions, bool Pooled)
{
    public string Source => "ours";
}

public sealed record ExclusionDto(string Reason, int Count);

/// <summary>A format's odds. AI feasibility, work per video and rating status sit beside the odds and are never
/// blended into them (handoff 2.3). ChanceBest is null unless at least two formats have results and this is one
/// of them: a lone format is best by default, not on evidence.</summary>
public sealed record FormatRowDto(
    Guid FormatId, string Key, string Name, FormatLength ExpectedLength, bool IsActive,
    int AiFeasibility, int WorkPerVideo, RatingStatus RatingStatus,
    ThreeWaysDto Rates, double ChanceAboveB0, double? ChanceBest, int ChannelsToSettle, int? MedianAgeAtEnrolmentDays,
    string Sentence);

public sealed record SpreadTestDto(double Statistic, double P, int Runs, bool Skipped, bool Detected, double Alpha);

/// <summary>Kind is NoGoodBet, Named or CannotTell, in that order of precedence: "no good bet" is said whatever
/// the ranking. BestFormatId is set only when Kind is Named, never beside "no good bet".
/// LeaderProbability is the top format's, named or not.</summary>
public sealed record VerdictDto(
    string Kind, Guid? BestFormatId, string? BestFormatName, NoBestFormatReason? Reason, double LeaderProbability,
    double WorstCaseLeaderProbability, bool NoGoodBet, double GoodBetThreshold, string Sentence);

/// <summary>FailuresToLoseName is set only for a named leader (grid weights held fixed); ChannelsToCompareTwo
/// only when no format is named.</summary>
public sealed record ChangeOurMindsDto(int? FailuresToLoseName, int? ChannelsToCompareTwo, IReadOnlyList<string> Notes);

/// <summary>A split never names a best format and never runs the spread test. Its rates are unpooled (Jeffreys).</summary>
public sealed record SplitDto(string Name, string Description, IReadOnlyList<SplitRowDto> Rows);

public sealed record SplitRowDto(string Label, RateDto Rate);

/// <summary>The secondary view by our own tags. Withheld (Shown false, with the reason) unless the labeller
/// version's check passed, or the data is synthetic.</summary>
public sealed record LabelledViewDto(
    bool Shown, string? WithheldReason, string LabellerVersion, LabelCheckGate? Gate, string Caveat,
    IReadOnlyList<LabelAgreementRowDto> Agreement, IReadOnlyList<LabelledRateRowDto> Rows);

/// <summary>Enrolled channels in one search format, by labelled outcome. Agreement is Same / (Same + Other),
/// null when no channel has an assigned format.</summary>
public sealed record LabelAgreementRowDto(
    Guid FormatId, string Key, int Same, int Other, int Mixed, int None, int TooFewLabels, double? Agreement);

public sealed record LabelledRateRowDto(Guid FormatId, string Key, string Name, RateDto Headline);
