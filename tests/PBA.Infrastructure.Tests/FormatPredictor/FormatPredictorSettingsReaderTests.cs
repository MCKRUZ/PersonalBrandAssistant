using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The status report reads settings only through this view, so a field that fails to map would show the owner a
// wrong gate or ceiling. The quota day must be Google's Pacific day, or the report and the guard disagree.
public class FormatPredictorSettingsReaderTests
{
    [Fact]
    public void Read_MapsOptions_AndUsesPacificQuotaDay()
    {
        var options = new TestOptionsMonitor<FormatPredictorOptions>(new FormatPredictorOptions
        {
            Enabled = true,
            ApprovalReference = "2026-12-01 ticket 123",
            Quota = new FormatPredictorQuotaOptions { SearchDailyCalls = 80 },
            Enrolment = new FormatPredictorEnrolmentOptions { StratumTarget = 40 },
        });
        var reader = new FormatPredictorSettingsReader(options, new TestClock(new DateTimeOffset(2026, 7, 1, 6, 30, 0, TimeSpan.Zero)));

        var view = reader.Read();

        Assert.Equal(
            new FormatPredictorSettingsView(true, false, true, false, FormatPredictorSource.Fixture, new DateOnly(2026, 6, 30),
                4000, 80, 5000, 40),
            view);

        options.CurrentValue = new FormatPredictorOptions { ApprovalReference = "   " };
        Assert.False(reader.Read().HasApprovalReference);
    }
}
