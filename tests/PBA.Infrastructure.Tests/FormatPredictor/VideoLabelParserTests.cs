using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.LabellerTestFormats;

namespace PBA.Infrastructure.Tests.FormatPredictor;

public class VideoLabelParserTests
{
    private static LabelAttempt Parse(string? reply) => VideoLabelParser.Parse(reply, Both);

    [Theory]
    [InlineData("{\"format\":\"history-documentary\",\"storyType\":\"TrueStory\"}")]
    [InlineData("```json\n{\"format\":\"history-documentary\",\"storyType\":\"TrueStory\"}\n```")]
    [InlineData("Here you go: {\"format\":\"History-Documentary\",\"storyType\":\"truestory\"} done")]
    [InlineData("{\"Format\":\"history-documentary\",\"storyType\":\"TrueStory\",\"confidence\":0.9}")]
    public void Valid_IsLabelled(string reply)
    {
        var attempt = Parse(reply);

        Assert.Equal(LabelAttemptKind.Labelled, attempt.Kind);
        Assert.Equal(History.Id, attempt.FormatId);
        Assert.Equal(StoryType.TrueStory, attempt.StoryType);
    }

    [Fact]
    public void None_IsLabelledAsNoneOfThese()
    {
        var attempt = Parse("{\"format\":\"NONE\",\"storyType\":\"Other\"}");

        Assert.Equal(LabelAttemptKind.Labelled, attempt.Kind);
        Assert.True(attempt.IsNoneOfThese);
        Assert.Null(attempt.FormatId);
    }

    // A brace inside a string must not end the object early.
    [Fact]
    public void BraceInsideString_IsNotTheEnd() =>
        Assert.Equal(LabelAttemptKind.Labelled,
            Parse("{\"note\":\"a } b \\\" {\",\"format\":\"motivational-quotes\",\"storyType\":\"Compilation\"}").Kind);

    [Theory]
    [InlineData(null, LabelAttempt.NotJson)]
    [InlineData("I think it is a history video.", LabelAttempt.NotJson)]
    [InlineData("{\"format\": history}", LabelAttempt.NotJson)]
    [InlineData("{\"format\":\"cooking\",\"storyType\":\"HowTo\"}", LabelAttempt.UnknownFormat)]
    [InlineData("{\"format\":1,\"storyType\":\"HowTo\"}", LabelAttempt.UnknownFormat)]
    [InlineData("{\"storyType\":\"HowTo\"}", LabelAttempt.UnknownFormat)]
    [InlineData("{\"format\":\"none\",\"storyType\":\"3\"}", LabelAttempt.UnknownStoryType)]
    [InlineData("{\"format\":\"none\",\"storyType\":\"99\"}", LabelAttempt.UnknownStoryType)]
    [InlineData("{\"format\":\"none\",\"storyType\":\"Explainer,HowTo\"}", LabelAttempt.UnknownStoryType)]
    [InlineData("{\"format\":\"none\",\"storyType\":\"Documentary\"}", LabelAttempt.UnknownStoryType)]
    public void Bad_IsRejectedWithItsCode(string? reply, string code)
    {
        var attempt = Parse(reply);

        Assert.Equal(LabelAttemptKind.Rejected, attempt.Kind);
        Assert.Equal(code, attempt.Code);
    }

    // A format switched off is not in the list the step passes, so a reply naming it is unknown.
    [Fact]
    public void FormatNotInTheList_IsUnknown() =>
        Assert.Equal(LabelAttempt.UnknownFormat,
            VideoLabelParser.Parse("{\"format\":\"history-documentary\",\"storyType\":\"Other\"}", [Quotes]).Code);
}
