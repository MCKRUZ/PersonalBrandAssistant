using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// Who ships (slice 7 plan Q35, Q36, Q40). Model A ships only if it beats B1 and beats A0, each gain's range at the
/// ship level above zero. Model B ships only if it beats A and beats the model then in use for "should I start this?"
/// (A if it shipped, otherwise B1). Fewer scored channels than the minimum is "not enough data" for both.
/// </summary>
public static class ShipRule
{
    public sealed record Decision(ModelVerdictKind ModelA, ModelVerdictKind ModelB, string? AFailed, string? BFailed);

    public static Decision Decide(IReadOnlyList<GainFigure> headlineGains, int scored, int minimumScored)
    {
        if (scored < minimumScored)
        {
            return new Decision(ModelVerdictKind.NotEnoughData, ModelVerdictKind.NotEnoughData, null, null);
        }
        var aFailed = Failed(headlineGains, FormatModelKind.A, [FormatModelKind.B1, FormatModelKind.A0]);
        var inUse = aFailed is null ? FormatModelKind.A : FormatModelKind.B1;
        var bFailed = Failed(headlineGains, FormatModelKind.B, [.. new[] { FormatModelKind.A, inUse }.Distinct()]);
        return new Decision(aFailed is null ? ModelVerdictKind.Ships : ModelVerdictKind.DidNotBeat,
            bFailed is null ? ModelVerdictKind.Ships : ModelVerdictKind.DidNotBeat, aFailed, bFailed);
    }

    // The first comparison whose range doesn't clear zero, named for the page; null when every one clears.
    private static string? Failed(IReadOnlyList<GainFigure> gains, FormatModelKind candidate, FormatModelKind[] comparisons)
    {
        foreach (var comparison in comparisons)
        {
            var gain = ModelScoring.Gain(gains, candidate, comparison);
            if (gain is null || gain.Gain.Low <= 0)
            {
                return $"{candidate} did not beat {comparison}";
            }
        }
        return null;
    }
}
