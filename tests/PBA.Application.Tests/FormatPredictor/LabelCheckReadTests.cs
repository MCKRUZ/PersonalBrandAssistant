using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

// The check is blind: if the owner could see the LLM's answer, or the running agreement, before answering, the
// result would measure how persuadable the owner is rather than how good the labels are.
public class LabelCheckReadTests
{
    [Theory]
    [InlineData(typeof(LabelCheckItemDto), true)]
    [InlineData(typeof(LabelCheckItemsDto), true)]
    [InlineData(typeof(LabelCheckSampleDto), false)] // its gate is null until close: see List_NewestFirstWithAnsweredCounts
    public void OwnerFacingDtos_CarryNothingOfTheLlmsAnswer(Type dto, bool noGate)
    {
        Assert.DoesNotContain(dto.GetProperties(), p => p.Name.Contains("Llm", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("Agree", StringComparison.OrdinalIgnoreCase) || (noGate && p.Name == "Gate"));
    }

    [Fact]
    public async Task Items_ShowWhatTheOwnerJudgesAndEveryChoiceTheLlmHad()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel(), title: "How I built a shed");
        var id = (await w.CreateOkAsync()).Id;

        var dto = (await w.ItemsAsync(id)).Value!;

        var item = Assert.Single(dto.Items);
        Assert.Equal(("How I built a shed", 600, false, false, "27", true), (item.Title, item.DurationSeconds, item.LikelyShort,
            item.MadeForKids, item.CategoryId, item.Answerable));
        Assert.Equal(Now.AddDays(-2).AddDays(29), item.TitleKeptUntil);
        Assert.Equal(["alpha", "beta", "gamma"], dto.Formats.Select(f => f.Key)); // gamma is switched off but was offered
        Assert.Equal(StoryTypeGuide.Entries.Count, dto.StoryTypes.Count);
        Assert.Equal(StoryTypeGuide.PrecedenceRule, dto.PrecedenceRule);
        Assert.True(dto.IsFixture);
        Assert.Equal((1, 0, 1), (dto.Size, dto.Answered, dto.StillToAnswer));
    }

    [Fact]
    public async Task Items_AfterAnswers_ShowTheOwnersAnswerAndWhatCanNoLongerBeAnswered()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(2);
        var id = (await w.CreateOkAsync()).Id;
        await w.AnswerAsync(id, 1, "none", StoryType.Other);
        w.Db.CohortVideoText.Remove(w.Db.CohortVideoText.Single(t => t.CohortVideoId == w.Items(id)[1].CohortVideoId));
        await w.Db.SaveChangesAsync();

        var items = (await w.ItemsAsync(id)).Value!.Items;

        Assert.Equal(("none", StoryType.Other), (items[0].OwnerFormatKey, items[0].OwnerStoryType));
        Assert.Equal((false, LabelCheckDropReason.TitleGone, (string?)null), (items[1].Answerable, items[1].DropReason, items[1].Title));
    }

    [Fact]
    public async Task Items_UnknownSample_IsNotFound()
    {
        Assert.Equal(ResultFailureType.NotFound, (await new LabelCheckWorld().ItemsAsync(Guid.NewGuid())).FailureType);
    }

    [Fact]
    public async Task Result_WhileOpen_RevealsOnlyProgress()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(3);
        var id = (await w.CreateOkAsync()).Id;
        await w.AnswerAsync(id, 1, "beta"); // a disagreement the owner must not see yet

        var r = await w.ResultAsync(id);

        Assert.False(r.IsClosed);
        Assert.Equal((3, 1), (r.Size, r.Answered));
        Assert.Null(r.Format);
        Assert.Null(r.Story);
        Assert.Null(r.Gate);
        Assert.Null(r.BothAgreements);
        Assert.Empty(r.Disagreements);
    }

    [Fact]
    public async Task Result_AfterClose_GivesEachRateWithItsRangeAndEveryDisagreement()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel(), format: w.A.Id, story: StoryType.Explainer, title: "agree");
        w.AddVideo(w.AddChannel(), format: w.A.Id, story: StoryType.HowTo, title: "story off");
        w.AddVideo(w.AddChannel(), failed: true, title: "failed");
        w.AddVideo(w.AddChannel(), title: "gone");
        var id = (await w.CreateOkAsync()).Id;
        var goneVideo = w.Db.CohortVideoText.Single(t => t.Title == "gone").CohortVideoId;
        foreach (var i in w.Items(id).Where(i => i.CohortVideoId != goneVideo))
        {
            await w.AnswerAsync(id, i.Position, "alpha", StoryType.Explainer);
        }

        w.Db.CohortVideoText.Remove(w.Db.CohortVideoText.Single(t => t.CohortVideoId == goneVideo));
        await w.Db.SaveChangesAsync();
        await w.CloseAsync(id);

        var r = await w.ResultAsync(id);

        Assert.True(r.IsClosed);
        var expectedFormat = LabelAgreement.Rate(2, 3)!.Value;
        Assert.Equal(new AgreementDto(2, 3, expectedFormat.Point, expectedFormat.Low, expectedFormat.High), r.Format);
        Assert.Equal(1, r.Story!.Agreements);
        Assert.Equal((1, 1), (r.BothAgreements!.Value, r.Excluded!.Value));
        Assert.Equal(1, r.DroppedByReason["TitleGone"]);
        Assert.Equal(LabelCheckGate.NotOnRealData, r.Gate);
        Assert.Equal(["failed", "story off"], r.Disagreements.Select(d => d.Title).Order());
        var failed = r.Disagreements.Single(d => d.Title == "failed");
        Assert.Equal((true, "", (StoryType?)null, "alpha", false, false),
            (failed.LlmFailed, failed.LlmFormatKey, failed.LlmStoryType, failed.OwnerFormatKey, failed.FormatAgrees, failed.StoryAgrees));
        var storyOff = r.Disagreements.Single(d => d.Title == "story off");
        Assert.Equal((true, false, StoryType.HowTo), (storyOff.FormatAgrees, storyOff.StoryAgrees, storyOff.LlmStoryType));
    }

    [Fact]
    public async Task List_NewestFirstWithAnsweredCounts()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(2);
        var older = (await w.CreateOkAsync()).Id;
        await w.AnswerAllAsync(older);
        await w.CloseAsync(older);
        w.Settings = Settings() with { Now = Now.AddDays(1) };
        var newer = (await w.CreateOkAsync()).Id;

        var list = (await new ListLabelCheckSamples.Handler(w.Db).Handle(new ListLabelCheckSamples.Query(), CancellationToken.None)).Value!;

        Assert.Equal([newer, older], list.Select(s => s.Id));
        Assert.Equal([0, 2], list.Select(s => s.Answered));
        Assert.Null(list[0].Gate);
        Assert.Equal(LabelCheckGate.NotOnRealData, list[1].Gate);
    }
}
