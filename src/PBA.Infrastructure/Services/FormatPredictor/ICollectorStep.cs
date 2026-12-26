namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// One unit of work in a collector pass. Steps run in DI registration order, each in the pass's scope:
/// discovery, tracking, existence sweep, enrolment. The order puts work with hard deadlines before enrolment,
/// the one step that can wait; <c>Collector_StepOrder_IsDiscoveryTrackingSweepEnrolment</c> pins it. Register
/// every step as scoped.
/// </summary>
public interface ICollectorStep
{
    string Name { get; }

    Task RunAsync(CancellationToken ct);
}
