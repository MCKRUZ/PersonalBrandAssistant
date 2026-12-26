namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>A rate's point estimate and its 90% range. Our estimate, never a YouTube figure.</summary>
public readonly record struct RateRange(double Estimate, double Low, double High)
{
    public double HalfWidth => (High - Low) / 2;
}
