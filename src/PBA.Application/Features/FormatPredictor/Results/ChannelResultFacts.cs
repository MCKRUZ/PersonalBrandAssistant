using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// What the outcome rule may see about one enrolled channel. UploadsChecksSucceeded is null when the channel
/// has no coverage row, which counts as no checks. Videos are its window videos only.
/// </summary>
public sealed record ChannelResultFacts(
    DateTimeOffset EnrolledAt, CohortStatus Status, DateTimeOffset? WindowClosedAt, int UploadsSeenAtEnrolment,
    int? UploadsChecksSucceeded, IReadOnlyList<WindowVideoFacts> Videos);

/// <summary>A window video: its day-14 row if one exists, and when it disappeared, if it did.</summary>
public sealed record WindowVideoFacts(DayFourteenRow? Reading, DateTimeOffset? VanishedAt, DateTimeOffset? AbsentSince);

/// <summary>The stored day-14 row. Levels and Reached are parallel: Reached[i] answers Levels[i].</summary>
public sealed record DayFourteenRow(ReadingStatus Status, DateTimeOffset DueAt, IReadOnlyList<long> Levels,
    IReadOnlyList<bool?> Reached, bool? LikelyShort);
