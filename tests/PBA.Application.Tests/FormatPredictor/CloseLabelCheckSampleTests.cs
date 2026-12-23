using PBA.Domain.Common;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

// Closing freezes the evidence the modelling slices are allowed on. A close with answers missing, a fixture result
// written as a verdict, or a too-small sample passing would all let unchecked labels through.
public class CloseLabelCheckSampleTests
{
    [Fact]
    public async Task Close_AnswerableItemsUnanswered_IsRefused()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(3);
        var id = (await w.CreateOkAsync()).Id;
        await w.AnswerAsync(id, 1, "alpha");

        var r = await w.CloseAsync(id);

        Assert.Equal(ResultFailureType.Conflict, r.FailureType);
        Assert.Null(w.Db.LabelCheckSamples.Single().ClosedAt);
    }

    [Fact]
    public async Task Close_FreezesCountsAndDropsWhatCanNoLongerBeAnswered()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel(), format: w.A.Id, story: StoryType.Explainer);
        w.AddVideo(w.AddChannel(), format: w.B.Id, story: StoryType.Explainer);
        w.AddVideo(w.AddChannel(), failed: true);
        w.AddVideo(w.AddChannel(), format: w.A.Id, story: StoryType.HowTo);
        var id = (await w.CreateOkAsync()).Id;
        var items = w.Items(id);
        var gone = items.Single(i => w.VideoOf(i).Id == w.Db.VideoLabels.Single(l => l.StoryType == StoryType.HowTo).CohortVideoId);
        foreach (var i in items.Where(i => i != gone))
        {
            await w.AnswerAsync(id, i.Position, "alpha", StoryType.Explainer);
        }

        w.Db.CohortVideoText.Remove(w.Db.CohortVideoText.Single(t => t.CohortVideoId == gone.CohortVideoId));
        await w.Db.SaveChangesAsync();
        w.Settings = Settings() with { Now = Now.AddHours(2) };

        var r = await w.CloseAsync(id);

        Assert.True(r.IsSuccess);
        var s = w.Db.LabelCheckSamples.Single();
        Assert.Equal((Now.AddHours(2), 3, 1, 1, 2, 1), (s.ClosedAt!.Value, s.Answered!.Value, s.Excluded!.Value,
            s.FormatAgreements!.Value, s.StoryAgreements!.Value, s.BothAgreements!.Value));
        Assert.Equal(LabelCheckDropReason.TitleGone, w.Items(id).Single(i => i.Position == gone.Position).DropReason);
        Assert.Equal(LabelCheckGate.NotOnRealData, s.Gate);
        Assert.Null(w.Record.CheckGate); // a fixture check is never a verdict on the labels
    }

    [Fact]
    public async Task Close_Twice_IsRefused()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(1);
        var id = (await w.CreateOkAsync()).Id;
        await w.AnswerAllAsync(id);
        await w.CloseAsync(id);

        Assert.Equal(ResultFailureType.Conflict, (await w.CloseAsync(id)).FailureType);
    }

    [Fact]
    public async Task Close_RealDataAllAgree_PassesAndWritesTheVersionRecord()
    {
        var w = new LabelCheckWorld(DataSource.YouTubeApi, checkSize: 5);
        w.AddLabelledChannels(5);
        var id = (await w.CreateOkAsync()).Id;
        await w.AnswerAllAsync(id);

        var r = await w.CloseAsync(id);

        Assert.Equal(LabelCheckGate.Passed, r.Value!.Gate);
        Assert.Equal((LabelCheckGate.Passed, id, Now), (w.Record.CheckGate!.Value, w.Record.CheckSampleId!.Value, w.Record.CheckClosedAt!.Value));
    }

    [Fact]
    public async Task Close_RealDataBelowThreshold_FailsAndBlocksARedraw()
    {
        var w = new LabelCheckWorld(DataSource.YouTubeApi, checkSize: 5);
        w.AddLabelledChannels(5);
        var id = (await w.CreateOkAsync()).Id;
        await w.AnswerAllAsync(id, "beta"); // the LLM said alpha for all

        var r = await w.CloseAsync(id);

        Assert.Equal(LabelCheckGate.Failed, r.Value!.Gate);
        Assert.Equal(LabelCheckGate.Failed, w.Record.CheckGate);
        Assert.Equal(ResultFailureType.Conflict, (await w.CreateAsync()).FailureType);
    }

    [Fact]
    public async Task Close_RealDataTooFewAnswered_IsInsufficientAndAllowsARedraw()
    {
        var w = new LabelCheckWorld(DataSource.YouTubeApi, checkSize: 5);
        w.AddLabelledChannels(5);
        var id = (await w.CreateOkAsync()).Id;
        await w.AnswerAsync(id, 1, "alpha");
        await w.AnswerAsync(id, 2, "alpha");
        await w.AnswerAsync(id, 3, "alpha");
        w.Db.CohortVideoText.RemoveRange(w.Items(id).Where(i => i.Position > 3)
            .Select(i => w.Db.CohortVideoText.Single(t => t.CohortVideoId == i.CohortVideoId)));
        await w.Db.SaveChangesAsync();

        var r = await w.CloseAsync(id);

        Assert.Equal(LabelCheckGate.InsufficientAnswers, r.Value!.Gate); // 3 of 5 is under 80%
        Assert.Null(w.Record.CheckGate);
        w.AddLabelledChannels(2); // the two titles that went took their channels out of the eligible pool
        var redraw = await w.CreateAsync();
        Assert.True(redraw.IsSuccess);
        Assert.NotEqual(id, redraw.Value!.Id);
    }

    [Fact]
    public async Task Close_LlmFailureAnswered_CountsAsDisagreementOnBoth()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel(), failed: true);
        var id = (await w.CreateOkAsync()).Id;
        await w.AnswerAllAsync(id);

        await w.CloseAsync(id);

        var s = w.Db.LabelCheckSamples.Single();
        Assert.Equal((1, 0, 0), (s.Answered!.Value, s.FormatAgreements!.Value, s.StoryAgreements!.Value));
    }

    [Fact]
    public async Task Close_UnknownSample_IsNotFound()
    {
        var w = new LabelCheckWorld();

        Assert.Equal(ResultFailureType.NotFound, (await w.CloseAsync(Guid.NewGuid())).FailureType);
    }
}
