using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Tracking;

/// <summary>
/// A settled day-N result. <see cref="Reading"/> and <see cref="AgeHours"/> are set for
/// <see cref="ReadingStatus.OnTime"/> and <see cref="ReadingStatus.Late"/>, and null for
/// <see cref="ReadingStatus.Missing"/>.
/// </summary>
public sealed record ReadingResult(ReadingStatus Status, ViewReading? Reading, double? AgeHours);
