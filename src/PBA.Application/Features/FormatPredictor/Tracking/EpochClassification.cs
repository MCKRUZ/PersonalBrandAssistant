namespace PBA.Application.Features.FormatPredictor.Tracking;

/// <summary>
/// The view-count epoch a video was published in (the boundary date it started on, or null before every
/// boundary), and whether its window up to the reading day touched a boundary day.
/// </summary>
public sealed record EpochClassification(DateOnly? EpochStartedOn, bool CrossedEpochChange);
