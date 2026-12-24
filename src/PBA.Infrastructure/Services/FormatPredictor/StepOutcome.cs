using PBA.Application.Common.Interfaces;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// How one collector step ended in one attempt. <see cref="Ending"/> is <see cref="Finished"/>, a
/// <see cref="PublicChannelErrorCodes"/> stop code, <see cref="Error"/> when the step threw, or a step's own stop
/// (labelling's daily cap, for example). <see cref="Due"/> is the work the step had to do; <see cref="Done"/> is
/// how much of it YouTube answered (returned or omitted); <see cref="Refusals"/> counts our own ceiling's refusals.
/// Whether the step runs again today follows the code table (<see cref="PublicChannelErrorCodes.Reruns"/>).
/// </summary>
public sealed record StepOutcome(string Ending, int Due, int Done, int Refusals)
{
    public const string Finished = CollectorStepEndings.Finished;
    public const string Error = CollectorStepEndings.Error;

    public static StepOutcome Threw { get; } = new(Error, 0, 0, 0);

    /// <summary>True when the step runs again on a later tick today, within the attempt cap.</summary>
    public bool Reruns => EndingReruns(Ending);

    /// <summary>True when the later steps of this attempt must not run.</summary>
    public bool StopsPass => Ending is PublicChannelErrorCodes.Misconfigured;

    /// <summary>
    /// The code table's rerun column for a stored ending. A step's own stops (labelling's daily cap, for example)
    /// are not public-channel codes and never rerun; an error always does.
    /// </summary>
    public static bool EndingReruns(string ending) => ending == Error
        || (PublicChannelErrorCodes.All.Contains(ending, StringComparer.Ordinal) && PublicChannelErrorCodes.Reruns(ending));

    /// <summary>Builds the outcome from a step's two stop codes (either may be null); the more severe one wins.</summary>
    public static StepOutcome FromStops(string? first, string? second, int due, int done) =>
        new(PublicChannelErrorCodes.MoreSevere(first, second) ?? Finished, due, done,
            (first == PublicChannelErrorCodes.QuotaRefused ? 1 : 0) + (second == PublicChannelErrorCodes.QuotaRefused ? 1 : 0));
}
