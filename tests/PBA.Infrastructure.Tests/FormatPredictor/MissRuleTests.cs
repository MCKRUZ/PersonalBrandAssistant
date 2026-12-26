using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// A miss counts at most once per Pacific quota day and only MinHoursBetweenMisses after the last counted one,
// so two reads either side of midnight can't vanish a video that was briefly unavailable.
public class MissRuleTests
{
    private static readonly TimeSpan Pst = TimeSpan.FromHours(-8);

    [Fact]
    public void Counts_NoPreviousMiss_True() =>
        Assert.True(MissRule.Counts(null, new DateTimeOffset(2026, 12, 1, 11, 0, 0, Pst), 20));

    [Fact]
    public void Counts_SameQuotaDay_False()
    {
        var last = new DateTimeOffset(2026, 12, 1, 11, 0, 0, Pst);
        Assert.False(MissRule.Counts(last, last.AddHours(6), 20));
    }

    [Fact]
    public void Counts_NextQuotaDayUnderMinHours_False()
    {
        var last = new DateTimeOffset(2026, 12, 1, 23, 30, 0, Pst);
        Assert.False(MissRule.Counts(last, new DateTimeOffset(2026, 12, 2, 0, 30, 0, Pst), 20));
    }

    [Fact]
    public void Counts_NextQuotaDayAtMinHours_True()
    {
        var last = new DateTimeOffset(2026, 12, 1, 12, 0, 0, Pst);
        Assert.True(MissRule.Counts(last, last.AddHours(20), 20));
    }

    [Fact]
    public void Counts_MinHoursOption_Respected()
    {
        var last = new DateTimeOffset(2026, 12, 1, 11, 0, 0, Pst);
        Assert.False(MissRule.Counts(last, last.AddHours(24), 30));
        Assert.True(MissRule.Counts(last, last.AddHours(30), 30));
    }

    [Theory]
    [InlineData(1, 2, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, true)]
    public void Vanishes_AtThreshold(int misses, int vanishAfter, bool expected) =>
        Assert.Equal(expected, MissRule.Vanishes(misses, vanishAfter));
}
