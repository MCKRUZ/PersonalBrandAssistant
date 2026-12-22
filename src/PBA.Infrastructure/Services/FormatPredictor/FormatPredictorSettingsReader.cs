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
        return new FormatPredictorSettingsView(
            o.Enabled, o.DerivedMetricsApproved, !string.IsNullOrWhiteSpace(o.ApprovalReference), o.ConfirmApprovalRevoked,
            o.Source, QuotaDay.For(timeProvider.GetUtcNow()),
            o.Quota.SharedDailyUnits, o.Quota.SearchDailyCalls, o.Quota.BatchGetStatsDailyCalls, o.Enrolment.StratumTarget);
    }
}
