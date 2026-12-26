using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor.Owner;

/// <summary>
/// Slice 8 plan, section 3: one meaning of "synthetic". Every code path that asks whether a source is synthetic goes
/// through IsFixture, so the owner's fixture rows can never pass for live data and real owner rows never for fixtures.
/// </summary>
public class DataSourceRulesTests
{
    [Theory]
    [InlineData(DataSource.Unknown, false, false)]
    [InlineData(DataSource.Fixture, true, false)]
    [InlineData(DataSource.YouTubeApi, false, false)]
    [InlineData(DataSource.OwnerFixture, true, true)]
    [InlineData(DataSource.OwnerYouTubeApi, false, true)]
    public void Rules_EverySource_MeanWhatThePlanSays(DataSource source, bool fixture, bool owner)
    {
        Assert.Equal(fixture, source.IsFixture());
        Assert.Equal(owner, source.IsOwner());
    }

    [Fact]
    public void Rules_CoverEveryEnumValue()
    {
        // A new source added later must be placed in the table above, or this fails.
        Assert.Equal(5, Enum.GetValues<DataSource>().Length);
    }

    [Theory]
    [InlineData(DataSource.Fixture, DataSource.OwnerFixture)]
    [InlineData(DataSource.YouTubeApi, DataSource.OwnerYouTubeApi)]
    public void OwnerSourceFor_CohortSource_PairsAsPlanned(DataSource cohort, DataSource expected) =>
        Assert.Equal(expected, cohort.OwnerSourceFor());

    [Theory]
    [InlineData(DataSource.Unknown)]
    [InlineData(DataSource.OwnerFixture)]
    [InlineData(DataSource.OwnerYouTubeApi)]
    public void OwnerSourceFor_NotACohortSource_Throws(DataSource source) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => source.OwnerSourceFor());
}
