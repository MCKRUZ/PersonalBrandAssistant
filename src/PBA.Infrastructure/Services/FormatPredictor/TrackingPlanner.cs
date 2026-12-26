namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Pure ordering for tracking's calls, so a starved bucket spends what it has on the most valuable work.
/// Stats: a reading is urgent once its open deadline (EarlySettleBy until the day-7 row exists or that deadline
/// has passed, then SettleBy) is within LateToleranceDays; urgent ones go first by that deadline, the rest by
/// SettleBy (oldest publish first). Every tie breaks on the ordinal ID, so the order never depends on how rows
/// were loaded.
/// </summary>
public static class TrackingPlanner
{
    public static IReadOnlyList<StatsCandidate> OrderStats(
        IReadOnlyList<StatsCandidate> candidates, int lateToleranceDays, DateTimeOffset now)
    {
        var tolerance = TimeSpan.FromDays(lateToleranceDays);
        return [.. candidates
            .Select(c => (Candidate: c, Open: c.HasEarlyRow || c.EarlySettleBy <= now ? c.SettleBy : c.EarlySettleBy))
            .Select(x => (x.Candidate, Urgent: now >= x.Open - tolerance, Key: x.Open))
            .OrderByDescending(x => x.Urgent)
            .ThenBy(x => x.Urgent ? x.Key : x.Candidate.SettleBy)
            .ThenBy(x => x.Candidate.VideoId, StringComparer.Ordinal)
            .Select(x => x.Candidate)];
    }

    public static IReadOnlyList<UploadsCandidate> OrderUploadsChecks(IReadOnlyList<UploadsCandidate> candidates) =>
        [.. candidates
            .OrderBy(c => c.LastSuccessfulCheckAt is not null)
            .ThenBy(c => c.LastSuccessfulCheckAt)
            .ThenBy(c => c.ChannelId, StringComparer.Ordinal)];

    public static IReadOnlyList<DetailsCandidate> OrderDetails(IReadOnlyList<DetailsCandidate> candidates) =>
        [.. candidates
            .OrderBy(c => c.FirstSeenAt)
            .ThenBy(c => c.VideoId, StringComparer.Ordinal)];
}
