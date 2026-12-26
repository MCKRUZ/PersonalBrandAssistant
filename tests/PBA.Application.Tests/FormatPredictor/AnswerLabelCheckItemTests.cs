using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

// The owner's answer is the reference the LLM is scored against. It has to be one of the choices the LLM had,
// judged on the title the LLM saw, and it can't change once the result is frozen.
public class AnswerLabelCheckItemTests
{
    private static async Task<(LabelCheckWorld W, Guid Id)> OneItemAsync()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel());
        return (w, (await w.CreateOkAsync()).Id);
    }

    [Fact]
    public async Task Answer_KnownFormat_IsSaved()
    {
        var (w, id) = await OneItemAsync();
        w.Settings = Settings() with { Now = Now.AddHours(1) };

        Assert.True((await w.AnswerAsync(id, 1, "BETA", StoryType.HowTo)).IsSuccess);

        var item = w.Items(id).Single();
        Assert.Equal((w.B.Id, false, StoryType.HowTo, Now.AddHours(1)),
            (item.OwnerFormatDefinitionId, item.OwnerIsNoneOfThese, item.OwnerStoryType, item.AnsweredAt));
    }

    [Fact]
    public async Task Answer_None_IsSavedAsNoneOfThese()
    {
        var (w, id) = await OneItemAsync();

        Assert.True((await w.AnswerAsync(id, 1, "None")).IsSuccess);

        var item = w.Items(id).Single();
        Assert.True(item.OwnerIsNoneOfThese);
        Assert.Null(item.OwnerFormatDefinitionId);
    }

    [Fact]
    public async Task Answer_FormatSwitchedOffSinceTheVersionRan_IsAccepted()
    {
        var (w, id) = await OneItemAsync();

        Assert.True((await w.AnswerAsync(id, 1, "gamma")).IsSuccess);
    }

    [Fact]
    public async Task Answer_FormatTheVersionNeverListed_IsRefused()
    {
        var (w, id) = await OneItemAsync();
        w.Db.FormatDefinitions.Add(Format("delta"));
        await w.Db.SaveChangesAsync();

        var r = await w.AnswerAsync(id, 1, "delta");

        Assert.Equal(ResultFailureType.Validation, r.FailureType);
        Assert.Null(w.Items(id).Single().AnsweredAt);
    }

    [Fact]
    public async Task Answer_ChangedWhileOpen_KeepsTheLatest()
    {
        var (w, id) = await OneItemAsync();
        await w.AnswerAsync(id, 1, "alpha");

        await w.AnswerAsync(id, 1, "beta", StoryType.TrueStory);

        Assert.Equal((w.B.Id, StoryType.TrueStory), (w.Items(id).Single().OwnerFormatDefinitionId, w.Items(id).Single().OwnerStoryType));
    }

    [Fact]
    public async Task Answer_AfterClose_IsRefused()
    {
        var (w, id) = await OneItemAsync();
        await w.AnswerAsync(id, 1, "alpha");
        await w.CloseAsync(id);

        var r = await w.AnswerAsync(id, 1, "beta");

        Assert.Equal(ResultFailureType.Conflict, r.FailureType);
        Assert.Equal(w.A.Id, w.Items(id).Single().OwnerFormatDefinitionId);
    }

    [Fact]
    public async Task Answer_UnknownSampleOrPosition_IsNotFound()
    {
        var (w, id) = await OneItemAsync();

        Assert.Equal(ResultFailureType.NotFound, (await w.AnswerAsync(Guid.NewGuid(), 1, "alpha")).FailureType);
        Assert.Equal(ResultFailureType.NotFound, (await w.AnswerAsync(id, 2, "alpha")).FailureType);
    }

    [Fact]
    public async Task Answer_TitleGone_IsRefusedAndTheItemDropped()
    {
        var (w, id) = await OneItemAsync();
        w.Db.CohortVideoText.Remove(w.Db.CohortVideoText.Single());
        await w.Db.SaveChangesAsync();

        var r = await w.AnswerAsync(id, 1, "alpha");

        Assert.Equal(ResultFailureType.Conflict, r.FailureType);
        var item = w.Items(id).Single();
        Assert.Equal(LabelCheckDropReason.TitleGone, item.DropReason);
        Assert.Equal(Now, item.DroppedAt);
        Assert.Null(item.AnsweredAt);
    }

    [Fact]
    public async Task Answer_TitleChangedAfterTheDraw_IsRefusedAndTheItemDropped()
    {
        var (w, id) = await OneItemAsync();
        w.VideoOf(w.Items(id).Single()).TitleChangedAt = Now.AddMinutes(5);
        await w.Db.SaveChangesAsync();

        Assert.Equal(ResultFailureType.Conflict, (await w.AnswerAsync(id, 1, "alpha")).FailureType);
        Assert.Equal(LabelCheckDropReason.TitleChanged, w.Items(id).Single().DropReason);
    }

    [Fact]
    public async Task Answer_VideoDeleted_IsRefusedAndTheItemDropped()
    {
        var (w, id) = await OneItemAsync();
        w.Db.CohortVideos.Remove(w.VideoOf(w.Items(id).Single())); // the item is tracked, so EF applies the set-null
        await w.Db.SaveChangesAsync();
        Assert.Null(w.Items(id).Single().CohortVideoId);

        Assert.Equal(ResultFailureType.Conflict, (await w.AnswerAsync(id, 1, "alpha")).FailureType);
        Assert.Equal(LabelCheckDropReason.VideoDeleted, w.Items(id).Single().DropReason);
    }

    [Fact]
    public async Task Answer_TitleGoneAfterAnswering_KeepsTheAnswerButRefusesAChange()
    {
        var (w, id) = await OneItemAsync();
        await w.AnswerAsync(id, 1, "alpha");
        w.Db.CohortVideoText.Remove(w.Db.CohortVideoText.Single());
        await w.Db.SaveChangesAsync();

        var r = await w.AnswerAsync(id, 1, "beta");

        Assert.Equal(ResultFailureType.Conflict, r.FailureType);
        var item = w.Items(id).Single();
        Assert.Equal(w.A.Id, item.OwnerFormatDefinitionId);
        Assert.Null(item.DroppedAt);
    }

    [Theory]
    [InlineData(0, "alpha", StoryType.Explainer)]
    [InlineData(1, "", StoryType.Explainer)]
    [InlineData(1, "alpha", (StoryType)99)]
    public void Validator_BadInput_IsRejected(int position, string key, StoryType story)
    {
        var result = new AnswerLabelCheckItem.Validator().Validate(new AnswerLabelCheckItem.Command(Guid.NewGuid(), position, key, story));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validator_GoodInput_IsAccepted()
    {
        Assert.True(new AnswerLabelCheckItem.Validator()
            .Validate(new AnswerLabelCheckItem.Command(Guid.NewGuid(), 1, "none", StoryType.Other)).IsValid);
    }
}
