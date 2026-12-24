namespace PBA.Application.Features.FormatPredictor.Dtos;

/// <summary>Every found channel in the epoch, in exactly one group, overall and per search format.</summary>
public sealed record FunnelDto(FunnelCountsDto Overall, IReadOnlyList<FormatFunnelDto> ByFormat);

public sealed record FormatFunnelDto(Guid FormatId, string Key, FunnelCountsDto Counts);

/// <summary>
/// Found is the sum of every group. The out-of-scope groups are counted per rule (Q8). Enrolled channels are
/// broken down by outcome; Quitters counts enrolled channels whose result is due. Missing channels are broken
/// down by their window videos. UploadsAtEnrolmentUnknown and ReadingsWithoutLevel count data the page can't
/// fully use, so neither is hidden.
/// </summary>
public sealed record FunnelCountsDto(
    int Found, int OverSubscriberCap, int SubscribersHidden, int AgeUndeterminable, int TooOld, int FormatFull,
    int EvaluationFailed, int Unclassified, int VanishedBeforeEvaluation, int WaitingForEvaluation, int Enrolled,
    OutcomeCountsDto Outcomes, int Quitters, MissingByVideosDto MissingByWindowVideos, int UploadsAtEnrolmentUnknown,
    int ReadingsWithoutLevel);

public sealed record OutcomeCountsDto(
    int Success, int Failure, int Missing, int PoorlyWatched, int CrossedViewCountChange, int Overdue, int StillRunning);

public sealed record MissingByVideosDto(int One, int Two, int ThreeOrMore);
