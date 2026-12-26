using PBA.Application.Features.FormatPredictor.Retention;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// YouTube allows other channels' data for 30 days, or 36 months for statistics and derived data once PBA
// is approved. Every limit is applied one safety day early. Non-default limits make each class traceable.
public class RetentionPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly RetentionLimits Custom = new(
        SafetyMarginDays: 2, UnapprovedDays: 20, MetadataDays: 25, TextDays: 28,
        ConfirmationDays: 27, ApprovedMonths: 12, OwnTableDays: 100);

    private static readonly RetentionLimits Defaults = new(1, 30, 30, 30, 30, 36, 400);

    [Theory]
    [InlineData(RetentionClass.Derived, false, 18)]
    [InlineData(RetentionClass.Statistics, false, 18)]
    [InlineData(RetentionClass.Metadata, false, 23)]
    [InlineData(RetentionClass.Metadata, true, 23)]
    [InlineData(RetentionClass.Text, false, 26)]
    [InlineData(RetentionClass.Text, true, 26)]
    [InlineData(RetentionClass.Own, false, 98)]
    [InlineData(RetentionClass.Own, true, 98)]
    public void CutoffFor_EachClass_AppliesLimitMinusMargin(RetentionClass retentionClass, bool approved, int daysBack)
    {
        Assert.Equal(Now.AddDays(-daysBack), RetentionPolicy.CutoffFor(retentionClass, approved, Custom, Now));
    }

    [Theory]
    [InlineData(RetentionClass.Derived)]
    [InlineData(RetentionClass.Statistics)]
    public void CutoffFor_ApprovedDerivedAndStatistics_UseMonthsMinusMargin(RetentionClass retentionClass)
    {
        Assert.Equal(Now.AddMonths(-12).AddDays(2), RetentionPolicy.CutoffFor(retentionClass, true, Custom, Now));
    }

    [Fact]
    public void CutoffFor_EveryClassHandled()
    {
        foreach (var retentionClass in Enum.GetValues<RetentionClass>())
        {
            RetentionPolicy.CutoffFor(retentionClass, false, Defaults, Now);
            RetentionPolicy.CutoffFor(retentionClass, true, Defaults, Now);
        }
    }

    [Fact]
    public void CutoffFor_StatisticsUnapproved_Is30DaysMinusMargin()
    {
        Assert.Equal(Now.AddDays(-29), RetentionPolicy.CutoffFor(RetentionClass.Statistics, false, Defaults, Now));
    }

    [Fact]
    public void CutoffFor_StatisticsApproved_IsConfiguredMonths()
    {
        Assert.Equal(Now.AddMonths(-36).AddDays(1), RetentionPolicy.CutoffFor(RetentionClass.Statistics, true, Defaults, Now));
    }

    [Fact]
    public void CutoffFor_DerivedUnapproved_Is30DaysMinusMargin()
    {
        Assert.Equal(Now.AddDays(-29), RetentionPolicy.CutoffFor(RetentionClass.Derived, false, Defaults, Now));
    }

    [Theory]
    [InlineData(RetentionClass.Metadata)]
    [InlineData(RetentionClass.Text)]
    public void CutoffFor_MetadataApproved_Still30DaysMinusMargin(RetentionClass retentionClass)
    {
        Assert.Equal(Now.AddDays(-29), RetentionPolicy.CutoffFor(retentionClass, true, Defaults, Now));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CutoffFor_OwnWithNoLimit_ReturnsNull(bool approved)
    {
        Assert.Null(RetentionPolicy.CutoffFor(RetentionRegistry.Rules[typeof(FormatDefinition)], approved, Defaults, Now));
        Assert.Equal(Now.AddDays(-399),
            RetentionPolicy.CutoffFor(RetentionRegistry.Rules[typeof(QuotaLedgerEntry)], approved, Defaults, Now));
    }

    [Fact]
    public void ConfirmationCutoff_IsConfirmationDaysMinusMargin()
    {
        Assert.Equal(Now.AddDays(-25), RetentionPolicy.ConfirmationCutoff(Custom, Now));
    }
}
