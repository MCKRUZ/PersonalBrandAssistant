using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Owner;

/// <summary>
/// How an owner channel's result becomes an ending and a score (slice 8 plan, Q48 and 4.3). The result comes from the
/// study's own outcome rule; this only names it. Still running waits; overdue waits for the grace period, then can't be
/// scored as missing readings. A failure with no video in the window is "never started". Stopping posting is shown
/// beside the ending and never changes it.
/// </summary>
public static class OwnerScoreRule
{
    /// <summary>The ending, or null while the result can still settle.</summary>
    public static OwnerEnding? Ending(ChannelResult result, DateTimeOffset graceEndsAt, DateTimeOffset now) => result.Outcome switch
    {
        ChannelOutcome.StillRunning => null,
        ChannelOutcome.Overdue => now < graceEndsAt ? null : OwnerEnding.MissingReadings,
        ChannelOutcome.Missing => OwnerEnding.MissingReadings,
        ChannelOutcome.PoorlyWatched => OwnerEnding.PoorlyWatched,
        ChannelOutcome.CrossedViewCountChange => OwnerEnding.CrossedViewCountChange,
        ChannelOutcome.Failure when result.WindowVideos == 0 => OwnerEnding.NeverStarted,
        ChannelOutcome.Failure => OwnerEnding.Failure,
        ChannelOutcome.Success => OwnerEnding.Success,
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Outcome, "Unknown channel outcome."),
    };

    public static bool IsScored(OwnerEnding ending) =>
        ending is OwnerEnding.Success or OwnerEnding.Failure or OwnerEnding.NeverStarted;

    /// <summary>Reached and Brier for a scored ending; null for one that can't be scored. The worst case counts an
    /// unscorable ending as a failure, so it equals Brier for a scored one.</summary>
    public static (bool? Reached, double? Brier, double WorstCase) Score(double probability, OwnerEnding ending)
    {
        var worstCase = probability * probability;
        if (!IsScored(ending))
        {
            return (null, null, worstCase);
        }

        var reached = ending == OwnerEnding.Success;
        var gap = probability - (reached ? 1 : 0);
        return (reached, gap * gap, gap * gap);
    }
}
