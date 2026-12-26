namespace PBA.Domain.Entities.FormatPredictor;

/// <summary>
/// Own. How one step of one <see cref="CollectorPassRun"/> ended: "Finished", a public-channel stop code,
/// "Error", or the step's own stop. Due is the work it had; Done is how much YouTube answered.
/// </summary>
public class CollectorStepRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid CollectorPassRunId { get; init; }
    public required string Step { get; init; }
    public required string Ending { get; init; }
    public int Due { get; init; }
    public int Done { get; init; }
    public int Refusals { get; init; }

    // Retention clock.
    public DateTimeOffset EndedAt { get; init; }
}
