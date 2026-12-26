namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// The settings the outcome rule needs. ResultDueDays is window, grace, reading day and late tolerance
/// (60 + 2 + 14 + 2 = 78 by default): a channel's result is due that long after enrolment. OnTimeOnly is the
/// split that treats Late readings as missing (Q9).
/// </summary>
public sealed record OutcomeSettings(
    long Level, int ObservationDays, int UploadsGraceDays, int ReadingDay, int LateToleranceDays,
    IReadOnlyList<DateOnly> ViewCountEpochs, double PoorCoverageShare, double MissingShareLimit, bool OnTimeOnly = false)
{
    public const int QuitterUploads = 3;

    public int WindowDays => ObservationDays + UploadsGraceDays;

    public int ResultDueDays => WindowDays + ReadingDay + LateToleranceDays;
}
