namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>What one discovery run did: formats still below target, searches answered, and what stopped it.</summary>
public sealed record DiscoveryRunResult(int FormatsBelowTarget, int Searches, string? StopCode)
{
    public StepOutcome ToOutcome() => StepOutcome.FromStops(StopCode, null, FormatsBelowTarget, Searches);
}
