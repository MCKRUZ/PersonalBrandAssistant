using System.Globalization;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Results.Statistics;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>Every sentence the results page states as fact, in one place so the tests and the page agree.</summary>
public static class ResultsWording
{
    public const string Ours = "Our estimate, from our own readings. Not a YouTube figure.";

    public const string DiscoveryLimit = "Discovery searches videos, so a channel that posts more is likelier to be found. "
        + "Quitters post least, so quitting is probably undercounted and the headline is probably a little optimistic. "
        + "Nothing in the data can correct this, because the missed channels were never seen.";

    public const string PoolingLimit = "Rates are pooled over enrolment dates within one view-count epoch. "
        + "This assumes a format's odds don't drift within an epoch.";

    public const string ShrinkageNote = "The formats at either end are pulled toward the middle by design, most when they have few channels.";

    public const string GridHeldFixed = "Recomputed with the model's weights held fixed.";

    public const string CompareTwoNote = "Channels per format to tell a 10-point gap between two formats from chance "
        + "(80% power, 10% level). The test across all formats needs more.";

    public const string LabelledCaveat = "Only channels with at least 3 labelled videos; channels that posted little can't be "
        + "in it, so these rates are optimistic. Formats here are our tag, not the search that found the channel.";

    public static string Pct(double share) => (share * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

    public static string Views(long level) => level.ToString("N0", CultureInfo.InvariantCulture);

    public static string FormatSentence(RateDto headline, long level) => headline.N == 0
        ? "No channel in this format has a result yet."
        : $"Our estimate: between {Pct(headline.Low)} and {Pct(headline.High)} of channels like these reach "
          + $"{Views(level)} views, from {headline.N} channels, {headline.Quitters} of which posted fewer than 3 videos.";

    public static string Verdict(string kind, string? name, BestFormatVerdict verdict, double threshold, long headlineLevel) => kind switch
    {
        VerdictKinds.NoGoodBet => $"No format is a good bet on this evidence: every format's upper bound is under {Pct(threshold)}.",
        VerdictKinds.Named => $"{name} has the best odds: in {Pct(verdict.LeaderProbability)} of our draws it beats every other "
            + $"format, and in {Pct(verdict.WorstCaseLeaderProbability)} with missing results counted as failures.",
        _ => verdict.Reason switch
        {
            NoBestFormatReason.NotHeadlineView =>
                $"Formats are named only on the headline view: {Views(headlineLevel)} views, with late readings counted.",
            NoBestFormatReason.NotDefaultEpoch => "Formats are named only on the default epoch.",
            NoBestFormatReason.TooFewFormats => "Fewer than two formats have results yet, so there is nothing to compare.",
            _ => "The data can't tell the formats apart yet.",
        },
    };

    public static string RetentionNote(bool approved, int unapprovedDays, int approvedMonths, int resultDueDays) => approved
        ? $"Channel records and readings are kept for {approvedMonths} months, less a day. Channels found earlier have left every count here."
        : $"Without approval for derived figures, channel records and readings are deleted after {unapprovedDays} days. "
          + $"A channel's result is due {resultDueDays} days after enrolment, so no channel can resolve until approval is given.";
}

public static class VerdictKinds
{
    public const string NoGoodBet = "NoGoodBet";
    public const string Named = "Named";
    public const string CannotTell = "CannotTell";
}
