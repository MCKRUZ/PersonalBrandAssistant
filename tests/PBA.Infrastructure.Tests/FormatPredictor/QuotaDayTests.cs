using System.Globalization;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Google resets quota at Pacific midnight, which moves between UTC-7 and UTC-8 through the year.
public class QuotaDayTests
{
    [Theory]
    [InlineData("2026-07-16T06:59:00Z", "2026-07-15")]
    [InlineData("2026-07-16T07:00:00Z", "2026-07-16")]
    [InlineData("2026-01-16T07:59:00Z", "2026-01-15")]
    [InlineData("2026-01-16T08:00:00Z", "2026-01-16")]
    public void QuotaDay_LosAngelesZoneResolves(string instant, string expectedDay)
    {
        Assert.Equal(DateOnly.Parse(expectedDay, CultureInfo.InvariantCulture), QuotaDay.For(DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture)));
    }

    // The status report's "registered today" guard needs the instant the quota day began; it must be Pacific
    // midnight exactly, or a video registered just before or after it lands on the wrong side.
    [Theory]
    [InlineData("2026-01-16", "2026-01-16T08:00:00Z")]
    [InlineData("2026-03-08", "2026-03-08T08:00:00Z")]
    [InlineData("2026-03-09", "2026-03-09T07:00:00Z")]
    [InlineData("2026-07-16", "2026-07-16T07:00:00Z")]
    public void StartOf_IsMidnightPacific_RoundTrips(string day, string expectedStart)
    {
        var d = DateOnly.Parse(day, CultureInfo.InvariantCulture);

        var start = QuotaDay.StartOf(d);

        Assert.Equal(DateTimeOffset.Parse(expectedStart, CultureInfo.InvariantCulture), start);
        Assert.Equal(d, QuotaDay.For(start));
        Assert.Equal(d.AddDays(-1), QuotaDay.For(start.AddTicks(-1)));
    }
}
