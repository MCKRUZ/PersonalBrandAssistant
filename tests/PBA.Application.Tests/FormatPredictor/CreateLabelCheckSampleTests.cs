using PBA.Domain.Common;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

// The hand-check is the only evidence that the labels can be trusted before modelling. A draw that drifted between
// runs, let one creator fill it, or quietly left out the LLM's failures would make the 85% gate mean less than it says.
public class CreateLabelCheckSampleTests
{
    [Fact]
    public async Task Create_SameSeedSameData_DrawsTheSameVideos()
    {
        var w = new LabelCheckWorld(checkSize: 5);
        w.AddLabelledChannels(20, videosEach: 3);
        var first = await w.CreateOkAsync(seed: 42);
        var firstVideos = w.Items(first.Id).Select(i => i.CohortVideoId).ToList();
        w.Db.LabelCheckItems.RemoveRange(w.Items(first.Id));
        w.Db.LabelCheckSamples.Remove(w.Db.LabelCheckSamples.Single());
        await w.Db.SaveChangesAsync();

        var second = await w.CreateOkAsync(seed: 42);

        Assert.Equal(firstVideos, w.Items(second.Id).Select(i => i.CohortVideoId).ToList());
        Assert.Equal(42, w.Db.LabelCheckSamples.Single().Seed);
    }

    [Fact]
    public async Task Create_DifferentSeed_DrawsDifferentVideos()
    {
        var w = new LabelCheckWorld(checkSize: 5);
        w.AddLabelledChannels(20, videosEach: 3);
        var first = await w.CreateOkAsync(seed: 1);
        var firstVideos = w.Items(first.Id).Select(i => i.CohortVideoId).ToList();
        w.Db.LabelCheckItems.RemoveRange(w.Items(first.Id));
        w.Db.LabelCheckSamples.Remove(w.Db.LabelCheckSamples.Single());
        await w.Db.SaveChangesAsync();

        var second = await w.CreateOkAsync(seed: 2);

        Assert.NotEqual(firstVideos, w.Items(second.Id).Select(i => i.CohortVideoId).ToList());
    }

    [Fact]
    public async Task Create_ManyVideosPerChannel_DrawsAtMostOnePerChannel()
    {
        var w = new LabelCheckWorld(checkSize: 100);
        w.AddLabelledChannels(10, videosEach: 5);

        var dto = await w.CreateOkAsync();

        var channels = w.Items(dto.Id).Select(i => w.VideoOf(i).CohortChannelId).ToList();
        Assert.Equal(10, channels.Count);
        Assert.Equal(10, channels.Distinct().Count());
        Assert.Equal((100, 10, 50, 10), (dto.RequestedSize, dto.DrawnSize, dto.EligibleVideos, dto.EligibleChannels));
        Assert.Equal(Enumerable.Range(1, 10), w.Items(dto.Id).Select(i => i.Position));
    }

    [Fact]
    public async Task Create_MoreChannelsThanCheckSize_DrawsCheckSize()
    {
        var w = new LabelCheckWorld(checkSize: 5);
        w.AddLabelledChannels(20);

        var dto = await w.CreateOkAsync();

        Assert.Equal(5, dto.DrawnSize);
        Assert.Equal(5, w.Items(dto.Id).Count);
    }

    [Fact]
    public async Task Create_ExhaustedLabel_IsDrawnAndMarkedAsAnLlmFailure()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel(), failed: true);

        var dto = await w.CreateOkAsync();

        var item = Assert.Single(w.Items(dto.Id));
        Assert.True(item.LlmFailed);
        Assert.Null(item.LlmFormatDefinitionId);
        Assert.Null(item.LlmStoryType);
    }

    [Fact]
    public async Task Create_CopiesTheLlmAnswerOntoTheItem()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel(), format: w.B.Id, story: StoryType.HowTo);
        w.AddVideo(w.AddChannel(), none: true, story: StoryType.Other);

        var dto = await w.CreateOkAsync();

        var items = w.Items(dto.Id);
        Assert.Contains(items, i => i.LlmFormatDefinitionId == w.B.Id && !i.LlmIsNoneOfThese && i.LlmStoryType == StoryType.HowTo);
        Assert.Contains(items, i => i.LlmFormatDefinitionId is null && i.LlmIsNoneOfThese && i.LlmStoryType == StoryType.Other);
        Assert.All(items, i => Assert.False(i.LlmFailed));
    }

    [Fact]
    public async Task Create_LeavesOutVideosTheOwnerCouldNotJudgeAsLabelled()
    {
        var w = new LabelCheckWorld();
        var good = w.AddVideo(w.AddChannel());
        w.AddVideo(w.AddChannel(), pending: true);
        w.AddVideo(w.AddChannel(), withText: false);
        w.AddVideo(w.AddChannel()).Status = VideoTrackingStatus.Vanished;
        w.AddVideo(w.AddChannel(CohortStatus.Vanished));
        w.AddVideo(w.AddChannel()).TitleChangedAt = Now.AddDays(-1); // after the label at -3 days
        var renamedBefore = w.AddVideo(w.AddChannel());
        renamedBefore.TitleChangedAt = Now.AddDays(-3.5); // before the label: the LLM saw the current title
        await w.Db.SaveChangesAsync();

        var dto = await w.CreateOkAsync();

        Assert.Equal(2, dto.EligibleVideos);
        Assert.Equal(new[] { good.Id, renamedBefore.Id }.Order(), w.Items(dto.Id).Select(i => i.CohortVideoId!.Value).Order());
    }

    [Fact]
    public async Task Create_OpenSampleExists_ResumesIt()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(5);
        var first = await w.CreateOkAsync(seed: 1);

        var second = await w.CreateOkAsync(seed: 2);

        Assert.Equal(first.Id, second.Id);
        Assert.Single(w.Db.LabelCheckSamples);
    }

    [Fact]
    public async Task Create_VersionNeverRan_IsRefused()
    {
        var w = new LabelCheckWorld();
        w.Db.LabellerVersionRecords.Remove(w.Record);
        await w.Db.SaveChangesAsync();
        w.AddLabelledChannels(3);

        var r = await w.CreateAsync();

        Assert.Equal(ResultFailureType.Validation, r.FailureType);
    }

    [Fact]
    public async Task Create_NothingEligible_IsRefused()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel(), pending: true);

        var r = await w.CreateAsync();

        Assert.Equal(ResultFailureType.Validation, r.FailureType);
        Assert.Empty(w.Db.LabelCheckSamples);
    }

    [Fact]
    public async Task Create_RealDataWithFewerChannelsThanCheckSize_IsRefused()
    {
        var w = new LabelCheckWorld(DataSource.YouTubeApi, checkSize: 5);
        w.AddLabelledChannels(4, videosEach: 3);

        var r = await w.CreateAsync();

        Assert.Equal(ResultFailureType.Validation, r.FailureType);
        Assert.Empty(w.Db.LabelCheckSamples);
    }

    [Fact]
    public async Task Create_FixtureWithFewerChannelsThanCheckSize_DrawsWhatThereIs()
    {
        var w = new LabelCheckWorld(checkSize: 5);
        w.AddLabelledChannels(4);

        var dto = await w.CreateOkAsync();

        Assert.Equal(4, dto.DrawnSize);
    }

    [Theory]
    [InlineData(LabelCheckGate.Passed)]
    [InlineData(LabelCheckGate.Failed)]
    public async Task Create_RealDataVersionAlreadyDecided_IsRefused(LabelCheckGate gate)
    {
        var w = new LabelCheckWorld(DataSource.YouTubeApi, checkSize: 3);
        w.AddLabelledChannels(3);
        w.Record.CheckGate = gate;
        await w.Db.SaveChangesAsync();

        var r = await w.CreateAsync();

        Assert.Equal(ResultFailureType.Conflict, r.FailureType);
    }

    [Fact]
    public async Task Create_FixtureVersionAlreadyDecided_DrawsAgain()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(3);
        w.Record.CheckGate = LabelCheckGate.Passed;
        await w.Db.SaveChangesAsync();

        Assert.True((await w.CreateAsync()).IsSuccess);
    }

    [Fact]
    public async Task Create_RealDataAfterClosedSampleWithNoVerdict_DrawsANewOne()
    {
        var w = new LabelCheckWorld(DataSource.YouTubeApi, checkSize: 3);
        w.AddLabelledChannels(3);
        var first = await w.CreateOkAsync();
        var sample = w.Db.LabelCheckSamples.Single();
        (sample.ClosedAt, sample.Gate) = (Now, LabelCheckGate.InsufficientAnswers);
        await w.Db.SaveChangesAsync();

        var second = await w.CreateOkAsync();

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, w.Db.LabelCheckSamples.Count());
    }

    [Fact]
    public async Task Create_OtherSourcesLabels_AreNotDrawn()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(2);
        w.Settings = Settings(source: FormatPredictorSource.YouTubeApi, labelling: Labelling(checkSize: 1));

        var r = await w.CreateAsync();

        Assert.Equal(ResultFailureType.Validation, r.FailureType); // no YouTubeApi version record or labels
    }
}
