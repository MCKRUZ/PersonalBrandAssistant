namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The one "does this miss count" rule for videos and channels. A miss counts when none has been counted yet,
/// or when it falls on a later Pacific quota day and at least the minimum hours after the last counted one,
/// so two reads either side of midnight never count twice. A counted miss increments ConsecutiveMisses and
/// sets LastMissAt; the caller does both.
/// </summary>
public static class MissRule
{
    public static bool Counts(DateTimeOffset? lastMissAt, DateTimeOffset now, int minHoursBetweenMisses) =>
        lastMissAt is not { } last
        || (QuotaDay.For(now) > QuotaDay.For(last) && now - last >= TimeSpan.FromHours(minHoursBetweenMisses));

    public static bool Vanishes(int consecutiveMisses, int vanishAfterMisses) => consecutiveMisses >= vanishAfterMisses;
}
