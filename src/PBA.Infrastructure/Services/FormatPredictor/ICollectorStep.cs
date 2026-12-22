namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// One unit of work in a collector pass. Steps run in DI registration order, each in the pass's scope:
/// discovery first, then enrolment, then (slice 3) tracking. Register every step as scoped.
/// </summary>
public interface ICollectorStep
{
    string Name { get; }

    Task RunAsync(CancellationToken ct);
}
