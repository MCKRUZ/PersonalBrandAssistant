using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>One field's agreement on a hand-check: the share agreed, its 90% Wilson range, and the answered count.</summary>
public readonly record struct AgreementRate(double Point, double Low, double High, int Answered);

/// <summary>
/// The hand-check's maths (owner question Q13). Each field is judged on its own against
/// <see cref="Threshold"/>; the range assumes the items are independent, which drawing one video per channel
/// brings closer to true.
/// </summary>
public static class LabelAgreement
{
    public const double Threshold = 0.85;

    /// <summary>The share of the requested size that must be answered before a sample can pass.</summary>
    public const double MinAnsweredShare = 0.8;

    private const double Z90 = 1.6448536269514722;

    public static AgreementRate? Rate(int agreements, int answered)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(agreements);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(agreements, answered);
        if (answered == 0)
        {
            return null;
        }

        var p = (double)agreements / answered;
        var z2 = Z90 * Z90;
        var denominator = 1 + z2 / answered;
        var centre = (p + z2 / (2.0 * answered)) / denominator;
        var half = Z90 * Math.Sqrt(p * (1 - p) / answered + z2 / (4.0 * answered * answered)) / denominator;
        return new AgreementRate(p, Math.Max(0, centre - half), Math.Min(1, centre + half), answered);
    }

    public static LabelCheckGate Gate(bool fixture, int requestedSize, int answered, int formatAgreements, int storyAgreements)
    {
        if (fixture)
        {
            return LabelCheckGate.NotOnRealData;
        }

        if (answered == 0 || answered < MinAnsweredShare * requestedSize)
        {
            return LabelCheckGate.InsufficientAnswers;
        }

        return (double)formatAgreements / answered >= Threshold && (double)storyAgreements / answered >= Threshold
            ? LabelCheckGate.Passed
            : LabelCheckGate.Failed;
    }
}
