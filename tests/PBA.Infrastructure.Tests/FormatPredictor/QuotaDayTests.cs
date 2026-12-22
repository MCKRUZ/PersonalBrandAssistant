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
}
