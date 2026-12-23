namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>A tracked video due a stats read. HasEarlyRow is true once its day-7 outcome row exists.</summary>
public sealed record StatsCandidate(Guid Id, string VideoId, DateTimeOffset EarlySettleBy, DateTimeOffset SettleBy, bool HasEarlyRow);
