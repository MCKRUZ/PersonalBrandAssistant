using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>A scored channel at one level: its result and every frozen model's saved prediction. ShortsShare is from
/// its Model A snapshot, null when no early video's length was known.</summary>
public sealed record ScoredChannel(Guid ChannelId, bool Succeeded, double? ShortsShare,
    IReadOnlyDictionary<FormatModelKind, double> Predictions);

/// <summary>A mean with its bootstrap range. For a paired gain the range is at the ship level (Q40).</summary>
public sealed record RangedValue(double Value, double Low, double High);

/// <summary>Candidate's paired Brier gain over Comparison: the comparison's squared error minus the candidate's,
/// averaged over channels. Above zero means the candidate is better.</summary>
public sealed record GainFigure(FormatModelKind Candidate, FormatModelKind Comparison, RangedValue Gain, int Channels);

public sealed record BrierFigure(FormatModelKind Model, RangedValue Score);

public sealed record CalibrationBin(double Predicted, double Observed, int Channels);

public sealed record CalibrationFigure(FormatModelKind Model, double MeanPredicted, RangedValue Observed,
    IReadOnlyList<CalibrationBin> Bins);

/// <summary>The gains for channels whose early videos were mostly Shorts, mostly long, or unknown. Reported only.</summary>
public sealed record SplitFigure(string Split, int Channels, IReadOnlyList<GainFigure> Gains);

public sealed record LevelFigures(long Level, int Channels, IReadOnlyList<BrierFigure> Brier, IReadOnlyList<GainFigure> Gains,
    IReadOnlyList<CalibrationFigure> Calibration, IReadOnlyList<SplitFigure> Splits, IReadOnlyList<GainFigure> WorstCase,
    int WorstCaseChannels);

/// <summary>Everything a verdict stores in <c>FiguresJson</c>. ViewCountEpochs are the live change dates it was scored
/// with: the one setting not covered by the freeze's hash (plan 5.4).</summary>
public sealed record VerdictFigures(
    long HeadlineLevel, double RangeTail, IReadOnlyList<LevelFigures> Levels, string? ModelAFailed, string? ModelBFailed,
    VerdictCounts Counts, IReadOnlyList<DateOnly> ViewCountEpochs);

/// <summary>How many test channels there were and why each unscored one was left out.</summary>
public sealed record VerdictCounts(
    int TestChannels, int Scored, int MissingResult, int PoorlyWatched, int CrossedChange, int LaterEpoch, int MissingPrediction,
    int LabelsLeftOut, int MinimumScored);
