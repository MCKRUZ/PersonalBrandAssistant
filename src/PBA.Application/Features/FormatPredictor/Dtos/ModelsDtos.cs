using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Results.Statistics;

namespace PBA.Application.Features.FormatPredictor.Dtos;

/// <summary>
/// The Models section (slice 7 plan 6). Stage is NotApproved, Collecting, Blocked, Frozen or Scored; Headline says it in
/// one sentence; InUse is "Model A" or "B1". Every figure is our own derived value (Source "ours").
/// </summary>
public sealed record FormatPredictorModelsDto(
    bool Synthetic, string Stage, string Headline, string InUse, long HeadlineLevel, FreezeGateDto? Gate, FreezeDto? Freeze,
    ModelVerdictDto? Verdict, OwnerTableDto? Owner, IReadOnlyList<ModelFormatCountDto> Formats, IReadOnlyList<LevelFitDto> Levels,
    IReadOnlyList<LeftOutFeatureDto> LeftOut, DateTimeOffset ComputedAt)
{
    public string Source => "ours";
}

/// <summary>Gates 1 and 2 before the freeze. LabelGateApplies is false on synthetic data (exempt, plan 5.1).</summary>
public sealed record FreezeGateDto(
    int TrainingChannels, int TrainingNeeded, int Successes, int SuccessesNeeded, int WithEarlyVideo, int WithUsableLabel,
    double? LabelShare, double LabelShareNeeded, bool LabelGateApplies, string Block);

public sealed record FreezeDto(
    DateTimeOffset FrozenAt, int TrainingChannels, IReadOnlyList<string> AcceptedLabellerVersions, int SlotsPerFormat,
    DateTimeOffset TestCloseBy, DateTimeOffset CloseAt, string CloseReason, bool Closed, DateTimeOffset ScoreAt, int TestChannels,
    int TestFinished, double RangeTail);

/// <summary>Training and test channels per format; formats that fill fast land mostly in training (plan 5.1).</summary>
public sealed record ModelFormatCountDto(Guid FormatId, string Key, string Name, int Training, int Test);

/// <summary>A level with fewer successes than the minimum gets no model: "too few successes to fit".</summary>
public sealed record LevelFitDto(long Level, bool Fitted, int? Successes, string? Note);

public sealed record ModelVerdictDto(
    string ModelA, string ModelB, string SentenceA, string SentenceB, DateTimeOffset ScoredAt, VerdictFigures Figures)
{
    public string Source => "ours";
}

/// <summary>"Should I start this?": Model A's chance for a brand-new channel, with a 90% range from refits (plan 6).</summary>
public sealed record OwnerTableDto(int NearCount, bool Extrapolation, int Refits, string Note, IReadOnlyList<OwnerRowDto> Rows);

public sealed record OwnerRowDto(
    Guid FormatId, string Key, string Name, RateRange Long, RateRange Shorts, int TrainingChannels, int AiFeasibility, int WorkPerVideo)
{
    public string Source => "ours";
}

public sealed record LeftOutFeatureDto(string Feature, string Reason);
