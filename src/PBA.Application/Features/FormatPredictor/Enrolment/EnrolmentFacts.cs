namespace PBA.Application.Features.FormatPredictor.Enrolment;

/// <summary>
/// Everything the enrolment rules may see. It deliberately has no field that could carry a view count, so
/// view counts cannot influence who joins the sample; EnrolmentFacts_HasNoViewCarryingField pins the set.
/// PublicUploadsSeen is null until the upload history has been read; FirstUploadAt is null with 0 uploads.
/// PublicUploadsSeen counts only uploads published before the decision time. FirstFoundAt is the age clock
/// with no uploads.
/// </summary>
public sealed record EnrolmentFacts(
    DateTimeOffset AccountCreatedAt, long? Subscribers, long VideoCount,
    DateTimeOffset? FirstUploadAt, long? PublicUploadsSeen, bool UploadHistoryComplete,
    int StratumEnrolledCount, DateTimeOffset FirstFoundAt);
