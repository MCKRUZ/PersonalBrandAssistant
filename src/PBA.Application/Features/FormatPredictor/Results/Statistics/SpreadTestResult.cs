namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// Whether format makes a detectable difference (slice 5 plan 4.4). Skipped, with P = 1, when every channel
/// succeeded or every channel failed: no spread can be seen then.
/// </summary>
public sealed record SpreadTestResult(double Statistic, double P, int Runs, bool Skipped)
{
    public bool Detected(double alpha) => !Skipped && P < alpha;
}
