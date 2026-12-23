using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.LabellingStepHarness;
using PBA.Application.Features.FormatPredictor.Labelling;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Gates, what gets labelled, and how labels are kept. Spend limits and failures are in LabellingStepLimitTests.
public class LabellingStepTests
{
    [Fact]
    public async Task Disabled_LabelsNothing()
    {
        var h = new LabellingStepHarness { Labelling = new() { Enabled = false } };
        h.AddVideo("a");

        var result = await h.RunAsync();

        Assert.Equal(LabellingRunResult.Disabled, result.StopCode);
        Assert.Empty(h.Sidecar.UserMessages);
        Assert.Empty(h.Labels());
    }

    // A stored label on live data is derived data, which needs YouTube's approval.
    [Fact]
    public async Task LiveSource_Unapproved_SendsNothing()
    {
        var h = new LabellingStepHarness { Approved = false };
        h.AddVideo("a");

        var result = await h.RunAsync();

        Assert.Equal(LabellingRunResult.NotApproved, result.StopCode);
        Assert.Empty(h.Sidecar.UserMessages);
        Assert.Empty(h.Labels());
    }

    [Fact]
    public async Task FixtureSource_NeverReachesTheAiClient_AndRecordsNoSpend()
    {
        var h = new LabellingStepHarness(DataSource.Fixture) { Approved = false };
        Enumerable.Range(0, 40).ToList().ForEach(i => h.AddVideo($"v{i}"));

        var result = await h.RunAsync();

        Assert.Empty(h.Sidecar.UserMessages);
        Assert.Equal(0, h.CallRows());
        Assert.Equal(40, h.Labels().Count);
        Assert.All(h.Labels(), l => Assert.Equal(LabellingStep.FixtureModel, l.RequestedModel));
        Assert.True(result.Labelled > 30, $"{result}");
    }

    [Fact]
    public async Task LiveSource_Approved_LabelsEachVideoOnce_WithTheAnswer()
    {
        var h = new LabellingStepHarness();
        var a = h.AddVideo("a");
        h.Sidecar.Handler = _ => Task.FromResult(Reply("none", "HowTo"));

        var result = await h.RunAsync();
        await h.RunAsync();

        Assert.Equal(1, result.Labelled);
        Assert.Equal(1, h.CallsFor("a"));
        var label = h.LabelOf(a);
        Assert.True(label.IsNoneOfThese);
        Assert.Null(label.FormatDefinitionId);
        Assert.Equal(StoryType.HowTo, label.StoryType);
        Assert.Equal(h.Labelling.Model, label.RequestedModel);
        Assert.Equal(1, h.CallRows());
    }

    [Fact]
    public async Task LabelledRow_IsNeverCalledAgainOrChanged()
    {
        var h = new LabellingStepHarness();
        var a = h.AddVideo("a");
        await h.RunAsync();
        var first = h.LabelOf(a);
        h.Sidecar.Handler = _ => Task.FromResult(Reply("none", "Other"));

        await h.RunAsync();

        Assert.Equal(1, h.CallsFor("a"));
        Assert.Equivalent(first, h.LabelOf(a));
    }

    [Fact]
    public async Task NewVersion_LabelsAgain_AndKeepsOldRows()
    {
        var h = new LabellingStepHarness();
        var a = h.AddVideo("a");
        await h.RunAsync();
        h.Labelling = new() { Enabled = true, DelayMs = 0, LabellerVersion = "v2" };
        h.Sidecar.Handler = _ => Task.FromResult(Reply("none", "Other"));

        await h.RunAsync();

        Assert.Equal(StoryType.Explainer, h.LabelOf(a, "v1").StoryType);
        Assert.Equal(StoryType.Other, h.LabelOf(a, "v2").StoryType);
    }

    [Fact]
    public async Task FirstRun_WritesVersionRecord_ThenAChangedFormatIsDrift()
    {
        var h = new LabellingStepHarness();
        h.AddVideo("a");
        await h.RunAsync();
        using (var db = h.Factory.CreateDbContext())
        {
            var record = db.LabellerVersionRecords.Single();
            Assert.Equal([h.Format.Id], record.FormatIds);
            Assert.Equal(h.LabelOf(db.CohortVideos.Single()).PromptHash, record.PromptHash);
            db.FormatDefinitions.Single().Description = "Re-described.";
            db.SaveChanges();
        }

        h.AddVideo("b");
        var result = await h.RunAsync();

        Assert.Equal(LabellingRunResult.PromptDrift, result.StopCode);
        Assert.Equal(0, h.CallsFor("b"));
    }

    [Fact]
    public async Task VanishedVideos_VanishedChannels_AndVideosWithoutText_AreSkipped()
    {
        var h = new LabellingStepHarness();
        var gone = new CohortChannel
        {
            ChannelId = "UCgone", StratumFormatId = h.Format.Id, FirstFoundAt = Start, Status = CohortStatus.Vanished,
            Source = DataSource.YouTubeApi,
        };
        h.Seed(gone);
        h.AddVideo("vanished", status: VideoTrackingStatus.Vanished);
        h.AddVideo("orphaned", channelId: gone.Id);
        h.AddVideo("textless", withText: false);
        h.AddVideo("ok");

        await h.RunAsync();

        Assert.Single(h.Sidecar.UserMessages);
        Assert.Equal(1, h.CallsFor("ok"));
    }

    // A new video's length arrives with its first stats reading, one pass after its title. Labelling it before then
    // would tag it blind to the strongest Short signal, while the owner's hand-check would later show the length.
    [Fact]
    public async Task VideoWithoutItsLengthYet_WaitsForIt()
    {
        var h = new LabellingStepHarness();
        h.AddVideo("lengthless", withLength: false);
        h.AddVideo("ok");

        await h.RunAsync();

        Assert.Equal((0, 1), (h.CallsFor("lengthless"), h.CallsFor("ok")));
        Assert.Contains("duration_seconds: 480", h.Sidecar.UserMessages.Single());
    }

    // Inactive formats are not offered, so the model can't answer with one.
    [Fact]
    public async Task Prompt_OffersOnlyActiveFormats_AndNoPerformanceData()
    {
        var h = new LabellingStepHarness();
        h.Seed(new FormatDefinition
        {
            Key = "switched-off", Name = "Off", Description = "Off.", IsActive = false, CreatedAt = Start,
        });
        var a = h.AddVideo("a");
        h.Seed(new CohortVideoSnapshot
        {
            CohortVideoId = a.Id, CapturedOn = DateOnly.FromDateTime(Start.UtcDateTime), CapturedAt = Start, Views = 987654,
            Source = DataSource.YouTubeApi,
        });

        await h.RunAsync();

        using var db = h.Factory.CreateDbContext();
        var onlyActive = VideoLabelPrompt.RenderSystem(
            [new LabelFormat(h.Format.Id, h.Format.Key, h.Format.Name, h.Format.Description, h.Format.ExpectedLength)]);
        Assert.Equal(VideoLabelPrompt.Hash(onlyActive), db.LabellerVersionRecords.Single().PromptHash);
        Assert.DoesNotContain("987654", h.Sidecar.UserMessages.Single());
    }
}
