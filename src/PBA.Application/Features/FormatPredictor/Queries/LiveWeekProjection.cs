using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>
/// Plan slice 6, section 5.3. Tracking's cost is measured from the week's ledger rows (each carries its step) and
/// divided by the channel-days tracked (each measured day's own tracked channels, summed, since the cohort grows
/// during the week), then scaled to <see cref="FullScaleChannels"/>. The existence sweep re-checks
/// each channel and video once every ExistenceRecheckDays, longer than a week, so its cost is worked out instead: the
/// batch calls a full cohort needs per cycle, spread over the cycle. Enrolment is a one-off cost per channel.
/// </summary>
public static class LiveWeekProjection
{
    public const int FullScaleChannels = 2000;

    public const string Label =
        "Projection and estimates from PBA's own ledger, not measurements: tracking is scaled from the week, " +
        "the sweep and enrolment are worked out by arithmetic.";

    private const int IdsPerCall = 50;

    /// <summary>One ledger row, as much of it as the projection and the day figures need.</summary>
    public sealed record LedgerFact(DateOnly Day, QuotaBucket Bucket, string Method, int Units, QuotaCallOutcome Outcome,
        string? Step, int? Requested, int? Returned);

    public static LiveProjectionDto Build(IReadOnlyList<LedgerFact> ledger, int trackedChannels, int trackedChannelDays,
        int trackedVideos, int enrolledThisWeek, int existenceRecheckDays)
    {
        var tracking = ledger.Where(r => r.Step == CollectorStepNames.Tracking).ToList();
        var days = tracking.Select(r => r.Day).Distinct().Count();
        var perChannel = PerChannelDay(tracking, QuotaBucket.Shared, trackedChannelDays);
        var statsPerChannel = PerChannelDay(tracking, QuotaBucket.BatchGetStats, trackedChannelDays);
        double? videosPerChannel = trackedChannels == 0 ? null : (double)trackedVideos / trackedChannels;

        // Per cycle at full scale: channels.list for every channel, and videos.list plus batchGetStats for every video.
        double? sweepVideoCalls = videosPerChannel is { } v ? Calls(FullScaleChannels * v) : null;
        double? sweepShared = sweepVideoCalls is { } vc ? (Calls(FullScaleChannels) + vc) / existenceRecheckDays : null;
        double? sweepStats = sweepVideoCalls / existenceRecheckDays;

        var enrolmentUnits = ledger.Where(r => r.Step == CollectorStepNames.Enrolment && r.Bucket == QuotaBucket.Shared)
            .Sum(r => r.Units);
        double? perEnrolled = enrolledThisWeek == 0 ? null : (double)enrolmentUnits / enrolledThisWeek;

        return new LiveProjectionDto(Label, FullScaleChannels, trackedChannels, days,
            perChannel, perChannel * FullScaleChannels, statsPerChannel * FullScaleChannels,
            existenceRecheckDays, videosPerChannel, sweepShared, sweepStats, perEnrolled);
    }

    private static double? PerChannelDay(IEnumerable<LedgerFact> rows, QuotaBucket bucket, int channelDays) =>
        channelDays == 0 ? null : (double)rows.Where(r => r.Bucket == bucket).Sum(r => r.Units) / channelDays;

    private static double Calls(double ids) => Math.Ceiling(ids / IdsPerCall);
}
