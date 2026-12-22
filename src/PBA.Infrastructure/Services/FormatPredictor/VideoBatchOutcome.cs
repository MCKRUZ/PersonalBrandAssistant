namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// What one <see cref="SplittingBatchCaller"/> run learned, keyed by video ID, never by response order.
/// Returned: the API answered with the item. Omitted: the API answered without it (an empty or not-found
/// answer omits every ID). Failed: never answered, so no miss may be counted. StopCode: the quota, rate or
/// approval refusal that ended the remaining calls, or null.
/// </summary>
public sealed record VideoBatchOutcome<T>(
    IReadOnlyDictionary<string, T> Returned,
    IReadOnlyList<string> Omitted,
    IReadOnlyList<string> Failed,
    string? StopCode);
