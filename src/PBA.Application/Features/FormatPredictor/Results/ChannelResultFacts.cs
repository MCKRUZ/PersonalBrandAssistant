using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// What the outcome rule may see about one enrolled channel. Videos are its window videos only. A channel with no
/// coverage row has no closed window, so rule 1 shows it as overdue, never dropped; the loader passes 0 checks.
/// UploadsSeenAtEnrolment is null only for a channel enrolled before slice 5 stored it: the quitter test then counts
/// its window videos alone, and the result flags it so the page can count it.
/// </summary>
public sealed record ChannelResultFacts(
    DateTimeOffset EnrolledAt, CohortStatus Status, DateTimeOffset? WindowClosedAt, int? UploadsSeenAtEnrolment,
    int UploadsChecksSucceeded, IReadOnlyList<WindowVideoFacts> Videos);

/// <summary>A window video: its day-14 row if one exists, and when it disappeared, if it did.</summary>
public sealed record WindowVideoFacts(DayFourteenRow? Reading, DateTimeOffset? VanishedAt, DateTimeOffset? AbsentSince);

/// <summary>The stored day-14 row. Levels and Reached are parallel: Reached[i] answers Levels[i].</summary>
public sealed record DayFourteenRow(ReadingStatus Status, DateTimeOffset DueAt, IReadOnlyList<long> Levels,
    IReadOnlyList<bool?> Reached, bool? LikelyShort);
