namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// One unit of work in a collector pass. Steps run in DI registration order, each in the pass's scope:
/// discovery, tracking, existence sweep, enrolment, labelling. The order puts work with hard deadlines before
/// enrolment and labelling, which can wait, and labels last so a pass labels the videos it just found;
/// <c>Collector_StepOrder_IsDiscoveryTrackingSweepEnrolmentLabelling</c> pins it. Register every step as scoped.
/// Each step reports how it ended, so the pass record can say which steps finished and which run again today.
/// </summary>
public interface ICollectorStep
{
    string Name { get; }

    Task<StepOutcome> RunAsync(CancellationToken ct);
}
