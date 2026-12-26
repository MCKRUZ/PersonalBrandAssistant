namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// A quota day so far: how many attempts ran, whether the latest one completed, and each step's last ending
/// (absent if it never ended).
/// </summary>
public sealed record CollectorDayState(int Attempts, bool LatestCompleted, IReadOnlyDictionary<string, string> LastEndings)
{
    public const int MaxAttempts = 3;

    /// <summary>True when the step runs in the next attempt: it never ended today, or its last ending reruns.</summary>
    public bool Needs(string step) => !LastEndings.TryGetValue(step, out var ending) || StepOutcome.EndingReruns(ending);

    /// <summary>
    /// True when nothing is left today, decided without building the steps: the attempts are used up, or the latest
    /// attempt completed and no step's ending reruns. A completed attempt ran every step it took, except after a
    /// Misconfigured stop, whose ending reruns, so no step can be left that never ended.
    /// </summary>
    public bool Settled => Attempts >= MaxAttempts
        || (Attempts > 0 && LatestCompleted && !LastEndings.Values.Any(StepOutcome.EndingReruns));
}
