using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Domain.Enums;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

public class StoryTypeGuideTests
{
    [Fact]
    public void Entries_CoverEveryStoryType_InDeclarationOrder() =>
        Assert.Equal(Enum.GetValues<StoryType>(), StoryTypeGuide.Entries.Select(e => e.Type));

    [Fact]
    public void PrecedenceRule_ListsTheEntriesInOrder() =>
        Assert.Contains(string.Join(", ", StoryTypeGuide.Entries.Select(e => e.Name)), StoryTypeGuide.PrecedenceRule);

    [Theory]
    [InlineData("Explainer", StoryType.Explainer)]
    [InlineData("howto", StoryType.HowTo)]
    [InlineData(" TrueStory ", StoryType.TrueStory)]
    public void TryParse_Names_IgnoringCase(string name, StoryType expected)
    {
        Assert.True(StoryTypeGuide.TryParse(name, out var type));
        Assert.Equal(expected, type);
    }

    // Enum.TryParse would accept every one of these.
    [Theory]
    [InlineData("3")]
    [InlineData("99")]
    [InlineData("Explainer,HowTo")]
    [InlineData("Documentary")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParse_RejectsNumbersCombinationsAndUnknowns(string? name) =>
        Assert.False(StoryTypeGuide.TryParse(name, out _));
}
