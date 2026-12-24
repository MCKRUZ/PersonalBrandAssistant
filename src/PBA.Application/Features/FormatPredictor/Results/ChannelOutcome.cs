namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>One enrolled channel's result (slice 5 plan section 3). Every enrolled channel lands in exactly one.</summary>
public enum ChannelOutcome
{
    Success,
    Failure,
    Missing,
    PoorlyWatched,
    CrossedViewCountChange,
    Overdue,
    StillRunning,
}
