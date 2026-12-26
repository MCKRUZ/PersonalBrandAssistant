namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>One format's resolved channels: Channels in the rate, Successes among them.</summary>
public readonly record struct FormatCount(int Successes, int Channels)
{
    public int Failures => Channels - Successes;
}
