using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Dtos;

/// <summary>
/// The "Your channels" section (slice 8 plan, section 7). Every figure is ours. Summary is null below
/// <see cref="OwnerSummaryDto.MinChannels"/> scored channels; Steps are the owner pass's last run of each owner step.
/// RegisterNote goes beside the registration form. HeadlineLevel is the level the summary and the table's lead columns use.
/// </summary>
public sealed record OwnerChannelsDto(
    bool Synthetic, IReadOnlyList<OwnerChannelDto> Channels, OwnerSummaryDto? Summary, IReadOnlyList<OwnerStepDto> Steps,
    IReadOnlyList<string> Notes, DateTimeOffset Now, long HeadlineLevel, string RegisterNote)
{
    public string Source => "ours";
}

/// <summary>
/// One registered channel. DueAt is when its result is due; DayCount counts days since registration. LastReadAt is the
/// owner pass's last successful uploads check of it, null until the first. VideoDays has one entry per tracked video, in
/// order: whole days from registration to its publish time (its first sighting until the publish time is read).
/// </summary>
public sealed record OwnerChannelDto(
    Guid Id, string ChannelId, Guid FormatId, string FormatName, OwnerPlannedLength PlannedLength, DateTimeOffset RegisteredAt,
    int DayCount, DateTimeOffset DueAt, CohortStatus Status, IReadOnlyList<OwnerPredictionDto> Predictions,
    IReadOnlyList<OwnerNoteDto> ChannelNotes, DateTimeOffset? LastReadAt, IReadOnlyList<int> VideoDays, int ObservationDays);

/// <summary>A prediction as locked at registration. Successes and Failures are null for Model A.</summary>
public sealed record OwnerPredictionDto(
    Guid Id, string Kind, long Level, double Probability, double Low, double High, int Channels, int? Successes, int? Failures,
    DateOnly? Epoch, DateTimeOffset PredictedAt, OwnerScoreDto? Score);

/// <summary>Reached and Brier are null when the ending can't be scored; WorstCaseBrier counts that as a failure.</summary>
public sealed record OwnerScoreDto(
    string Ending, bool Scored, bool? Reached, double? Brier, double WorstCaseBrier, bool StoppedPosting, DateTimeOffset ScoredAt);

public sealed record OwnerNoteDto(Guid Id, DateTimeOffset WrittenAt, string Text);

/// <summary>
/// The average Brier score of each model over the channels where both it and B0 were scored, at the headline level,
/// beside B0's on the same channels (Q49). Calibration is not shown below <see cref="MinCalibrationChannels"/>.
/// </summary>
public sealed record OwnerSummaryDto(long Level, int ScoredChannels, IReadOnlyList<OwnerModelSummaryDto> Models, string Sentence)
{
    public const int MinChannels = 2;
    public const int MinCalibrationChannels = 20;
}

public sealed record OwnerModelSummaryDto(string Kind, int Channels, double AverageBrier, double B0AverageBrier,
    double AverageWorstCaseBrier);

public sealed record OwnerStepDto(string Step, string Ending, DateTimeOffset EndedAt);
