namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>Why the page names no best format. Each maps to one plain sentence on the page.</summary>
public enum NoBestFormatReason
{
    NotHeadlineView,
    NotDefaultEpoch,
    TooFewFormats,
    NoDetectableDifference,
    NotClearlyAhead,
    WinsOnlyOnMissingResults,
}
