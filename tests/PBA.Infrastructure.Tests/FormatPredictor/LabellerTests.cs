using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.LabellerTestFormats;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Tests.FormatPredictor;

public class LabellerTests
{
    [Fact]
    public async Task Llm_SendsBothMessages_AtTemperatureZero_WithTheModel()
    {
        var client = new Mock<ISidecarClient>(MockBehavior.Strict);
        client.Setup(c => c.SendPromptAsync(It.IsAny<string>(), It.IsAny<string>(), "test/model", 0d, It.IsAny<CancellationToken>()))
            .ReturnsAsync("{\"format\":\"motivational-quotes\",\"storyType\":\"Compilation\"}");
        var context = Context();

        var attempt = await new LlmVideoLabeller(client.Object).LabelAsync(Input(), context, default);

        Assert.Equal(Quotes.Id, attempt.FormatId);
        client.Verify(c => c.SendPromptAsync(context.SystemPrompt, VideoLabelPrompt.RenderUser(Input()), "test/model", 0d,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // A provider's error can quote the input. The code stored and logged must be fixed text, never the message.
    [Theory]
    [InlineData(typeof(InvalidOperationException), LabelAttempt.Refused)]
    [InlineData(typeof(TimeoutException), LabelAttempt.Timeout)]
    [InlineData(typeof(HttpRequestException), LabelAttempt.HttpFailure)]
    [InlineData(typeof(FormatException), LabelAttempt.Unexpected)]
    public async Task Llm_ThrownCall_IsAFixedCode_WithNoTitle(Type exceptionType, string code)
    {
        var ex = (Exception)Activator.CreateInstance(exceptionType, "flagged_input: Secret title")!;
        var client = new Mock<ISidecarClient>();
        client.Setup(c => c.SendPromptAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<double?>(),
            It.IsAny<CancellationToken>())).ThrowsAsync(ex);

        var attempt = await new LlmVideoLabeller(client.Object).LabelAsync(Input("Secret title"), Context(), default);

        Assert.Equal(LabelAttemptKind.CallFailed, attempt.Kind);
        Assert.Equal(code, attempt.Code);
    }

    [Fact]
    public async Task Llm_Cancellation_Throws()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var client = new Mock<ISidecarClient>();
        client.Setup(c => c.SendPromptAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<double?>(),
            It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException(cts.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new LlmVideoLabeller(client.Object).LabelAsync(Input(), Context(), cts.Token));
    }

    [Fact]
    public async Task Fixture_IsDeterministic_AndCoversEveryOutcome()
    {
        var labeller = new FixtureVideoLabeller();
        var ids = Enumerable.Range(0, 2000).Select(i => $"FIXTURE_v{i}").ToList();

        var first = await Task.WhenAll(ids.Select(id => labeller.LabelAsync(Input(videoId: id), Context(), default)));
        var again = await Task.WhenAll(ids.Select(id => labeller.LabelAsync(Input(videoId: id), Context(), default)));

        Assert.Equal(first, again);
        Assert.InRange(first.Count(a => a.Kind == LabelAttemptKind.Rejected), 30, 90);
        Assert.InRange(first.Count(a => a.Kind == LabelAttemptKind.CallFailed), 15, 70);
        Assert.Contains(first, a => a.IsNoneOfThese);
        Assert.Contains(first, a => a.FormatId == History.Id);
        Assert.Contains(first, a => a.FormatId == Quotes.Id);
        Assert.Equal(Enum.GetValues<StoryType>().Length, first.Where(a => a.StoryType is not null).Select(a => a.StoryType).Distinct().Count());
    }

    // The failing 2% recover on their third call; the rejected 3% never do, so they exhaust.
    [Fact]
    public async Task Fixture_FailingIds_RecoverOnTheThirdCall_RejectedNever()
    {
        var labeller = new FixtureVideoLabeller();
        var ids = Enumerable.Range(0, 2000).Select(i => $"FIXTURE_v{i}").ToList();
        var firstCall = await Task.WhenAll(ids.Select(id => labeller.LabelAsync(Input(videoId: id), Context(1), default)));
        var thirdCall = await Task.WhenAll(ids.Select(id => labeller.LabelAsync(Input(videoId: id), Context(3), default)));

        var failing = Enumerable.Range(0, ids.Count).Where(i => firstCall[i].Kind == LabelAttemptKind.CallFailed).ToList();
        var rejected = Enumerable.Range(0, ids.Count).Where(i => firstCall[i].Kind == LabelAttemptKind.Rejected).ToList();

        Assert.All(failing, i => Assert.Equal(LabelAttemptKind.Labelled, thirdCall[i].Kind));
        Assert.All(rejected, i => Assert.Equal(LabelAttemptKind.Rejected, thirdCall[i].Kind));
    }
}
