namespace PBA.Application.Features.FormatPredictor.Tracking;

/// <summary>
/// A duration-only guess at whether a video is a Short. The API gives duration but not shape, so this is a
/// guess. A missing or zero duration (live and upcoming broadcasts) stays unknown.
/// </summary>
public static class LikelyShortRule
{
    public static bool? IsLikelyShort(int? durationSeconds, int maxSeconds) =>
        durationSeconds is null or <= 0 ? null : durationSeconds <= maxSeconds;
}
