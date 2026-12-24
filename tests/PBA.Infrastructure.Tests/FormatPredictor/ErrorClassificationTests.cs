using Xunit;
using PBA.Application.Common.Interfaces;
using Codes = PBA.Application.Common.Interfaces.PublicChannelErrorCodes;
using Category = PBA.Application.Common.Interfaces.PublicChannelErrorCategory;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// The code table of slice 6's plan, section 3, row by row. The consumers' own tests run every step-ending code
/// through discovery, enrolment, tracking, the sweep, the splitter and the meter (see <see cref="ErrorCodeData"/>).
/// </summary>
public class ErrorClassificationTests
{
    [Theory]
    [InlineData(Codes.Misconfigured, Category.StopPass, true)]
    [InlineData(Codes.QuotaExceeded, Category.StopStep, false)]
    [InlineData(Codes.NotApproved, Category.StopStep, false)]
    [InlineData(Codes.Transient, Category.StopStep, true)]
    [InlineData(Codes.RateLimited, Category.StopStep, true)]
    [InlineData(Codes.QuotaRefused, Category.StopStep, false)]
    [InlineData(Codes.RetentionUnhealthy, Category.Refuse, false)]
    [InlineData(Codes.NotFound, Category.NotFound, false)]
    [InlineData(Codes.Upstream, Category.RetryThenSplit, false)]
    public void Classify_EachRowOfTheTable(string code, Category category, bool reruns)
    {
        Assert.Equal(category, Codes.Classify(code));
        Assert.Equal(reruns, Codes.Reruns(code));
    }

    [Fact]
    public void Table_CoversEveryKnownCode_InSeverityOrder()
    {
        Assert.Equal(
            [Codes.Misconfigured, Codes.QuotaExceeded, Codes.NotApproved, Codes.Transient, Codes.RateLimited,
             Codes.QuotaRefused, Codes.RetentionUnhealthy, Codes.NotFound, Codes.Upstream],
            Codes.All);
        Assert.All(Codes.All, c =>
        {
            _ = Codes.Classify(c);
            _ = Codes.Reruns(c);
            _ = Codes.Failure<int>(c);
        });
    }

    [Fact]
    public void UnknownCode_Throws_Everywhere()
    {
        Assert.Throws<ArgumentException>(() => Codes.Classify("Nope"));
        Assert.Throws<ArgumentException>(() => Codes.Reruns("Nope"));
        Assert.Throws<ArgumentException>(() => Codes.Failure<int>("Nope"));
        Assert.Throws<ArgumentException>(() => Codes.MoreSevere("Nope", Codes.Upstream));
    }

    [Theory]
    [InlineData(Codes.QuotaRefused, Codes.Transient, Codes.Transient)]
    [InlineData(Codes.Misconfigured, Codes.QuotaExceeded, Codes.Misconfigured)]
    [InlineData(Codes.RateLimited, Codes.NotApproved, Codes.NotApproved)]
    [InlineData(null, Codes.RateLimited, Codes.RateLimited)]
    [InlineData(Codes.QuotaRefused, null, Codes.QuotaRefused)]
    [InlineData(null, null, null)]
    public void MoreSevere_TakesTheHigherRow(string? a, string? b, string? expected) =>
        Assert.Equal(expected, Codes.MoreSevere(a, b));

    [Fact]
    public void EndsStep_NullIsNotAStop() => Assert.False(Codes.EndsStep(null));
}
