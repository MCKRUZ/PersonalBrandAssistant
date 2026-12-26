using PBA.Application.Features.FormatPredictor.Tracking;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// Level flags are the only form in which a video's views outlive their raw rows, so "reached" must mean
// "at or above" the configured level, one flag per level.
public class ViewLevelsTests
{
    private static readonly long[] Defaults = [1_000, 10_000, 100_000];

    [Theory]
    [InlineData(0, false, false, false)]
    [InlineData(999, false, false, false)]
    [InlineData(1_000, true, false, false)]
    [InlineData(9_999, true, false, false)]
    [InlineData(10_000, true, true, false)]
    [InlineData(99_999, true, true, false)]
    [InlineData(100_000, true, true, true)]
    [InlineData(5_000_000, true, true, true)]
    public void Reached_ViewsAroundEachLevel_FlagsAtOrAbove(long views, bool first, bool second, bool third) =>
        Assert.Equal([first, second, third], ViewLevels.Reached(views, Defaults));

    [Fact]
    public void Reached_FlagsFollowLevelOrder_OnePerLevel()
    {
        var flags = ViewLevels.Reached(2_000, [500, 2_000, 50_000]);

        Assert.Equal([true, true, false], flags);
    }
}
