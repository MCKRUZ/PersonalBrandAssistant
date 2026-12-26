using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>Maps the live options and the Pacific quota day into the plain view the status query reads.</summary>
public sealed class FormatPredictorSettingsReader(
    IOptionsMonitor<FormatPredictorOptions> options, TimeProvider timeProvider) : IFormatPredictorSettingsReader
{
    public FormatPredictorSettingsView Read()
    {
        var o = options.CurrentValue;
        var now = timeProvider.GetUtcNow();
        var today = QuotaDay.For(now);
        return new FormatPredictorSettingsView(
            o.Enabled, o.DerivedMetricsApproved, !string.IsNullOrWhiteSpace(o.ApprovalReference), o.ConfirmApprovalRevoked,
            o.Source, today,
            o.Quota.SharedDailyUnits, o.Quota.SearchDailyCalls, o.Quota.BatchGetStatsDailyCalls, o.Enrolment.StratumTarget,
            now, QuotaDay.StartOf(today), o.Tracking.ToThresholds(),
            new LabellingSettingsView(o.Labelling.Enabled, o.Labelling.LabellerVersion, o.Labelling.MaxCallsPerDay,
                o.Labelling.CheckSize, o.Retention.TextDays - o.Retention.SafetyMarginDays),
            o.Results.ToView(o.Retention),
            new LiveWeekSettingsView(RecentDays(today),
                o.Quota.SharedGoogleLimit, o.Quota.SearchGoogleLimit, o.Quota.BatchGetStatsGoogleLimit),
            o.Models.ToView());
    }

    /// <summary>The days the live-week block reports on.</summary>
    public const int RecentDayCount = 7;

    private static IReadOnlyList<QuotaDayWindow> RecentDays(DateOnly today) =>
    [
        .. Enumerable.Range(0, RecentDayCount).Reverse()
            .Select(back => today.AddDays(-back))
            .Select(day => new QuotaDayWindow(day, QuotaDay.StartOf(day), QuotaDay.StartOf(day.AddDays(1)))),
    ];
}
