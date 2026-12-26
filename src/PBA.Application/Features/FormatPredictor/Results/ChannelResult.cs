namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// One channel's result. IsQuitter: fewer than 3 uploads by the end of its window, counting the uploads seen
/// at enrolment plus its window videos; the optimistic figure leaves these out (Q8). MissingVideos and
/// LevelNotStored are counted so the page can show them. Epoch is the view-count epoch in force at enrolment.
/// </summary>
public sealed record ChannelResult(
    ChannelOutcome Outcome, bool IsQuitter, int WindowVideos, int MissingVideos, int LevelNotStored,
    DateOnly? Epoch, ChannelLength Length, bool VanishedInWindow, bool UploadsAtEnrolmentUnknown);
