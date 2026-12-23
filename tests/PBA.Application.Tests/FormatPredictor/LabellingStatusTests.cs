using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

// The owner reads this block to decide whether labelling is healthy enough to hand-check. A video counted in the
// wrong bucket, a missed drift, or a channel format worked out differently from slice 5 would mislead that call.
public class LabellingStatusTests
{
    private static Task<FormatPredictorStatusDto> StatusAsync(LabelCheckWorld w) => RunAsync(w.Db, w.Settings, Healthy());

    [Fact]
    public async Task Videos_EachStateIsCountedOnce()
    {
        var w = new LabelCheckWorld();
        var ch = w.AddChannel();
        w.AddVideo(ch, format: w.A.Id);
        w.AddVideo(ch, none: true);
        w.AddVideo(ch, pending: true);
        var noLabelRow = w.AddVideo(ch);
        w.Db.VideoLabels.Remove(w.Db.VideoLabels.Single(l => l.CohortVideoId == noLabelRow.Id));
        w.AddVideo(ch, failed: true);
        w.AddVideo(ch, pending: true, withText: false);
        w.AddVideo(ch, pending: true, withText: false); // two awaiting, one gone, so swapping the two buckets shows
        w.AddVideo(ch, pending: true, withText: false).TitleChangedAt = Now.AddDays(-3);
        w.AddVideo(ch, format: w.B.Id).TitleChangedAt = Now.AddDays(-1); // renamed after the label at -3 days
        w.AddVideo(ch, pending: true, withLength: false); // waits for its first stats reading
        w.AddVideo(ch, pending: true).Status = VideoTrackingStatus.Vanished;
        w.AddVideo(w.AddChannel(CohortStatus.Vanished), pending: true);
        await w.Db.SaveChangesAsync();

        var v = (await StatusAsync(w)).OurLabels.Videos;

        Assert.Equal(new LabelledVideosDto(Labelled: 2, NoneOfThese: 1, Pending: 2, Exhausted: 1, AwaitingLength: 1, AwaitingText: 2,
            TextGoneUnlabelled: 1, TitleChanged: 1), v);
    }

    [Fact]
    public async Task OldestPending_IsTheAgeOfTheOldestUnlabelledVideoWithText()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel(), pending: true); // first seen 4 days ago

        var labels = (await StatusAsync(w)).OurLabels;

        Assert.Equal(96.0, labels.OldestPendingHours);
    }

    [Fact]
    public async Task OldestPending_NothingPending_IsNull()
    {
        var w = new LabelCheckWorld();
        w.AddVideo(w.AddChannel());

        Assert.Null((await StatusAsync(w)).OurLabels.OldestPendingHours);
    }

    [Fact]
    public async Task PromptDrift_RecordFromAnotherPrompt_IsReportedAndWarned()
    {
        var w = new LabelCheckWorld(); // its record's hash is "hash", not the rendered prompt's

        var status = await StatusAsync(w);

        Assert.True(status.OurLabels.PromptDrift);
        Assert.Contains(LabellingStatusReader.PromptDriftWarning, status.Warnings);
    }

    [Fact]
    public async Task PromptDrift_RecordFromTodaysPrompt_IsNotReported()
    {
        var w = new LabelCheckWorld();
        var hash = VideoLabelPrompt.Hash(VideoLabelPrompt.RenderSystem(await ActiveLabelFormats.LoadAsync(w.Db, CancellationToken.None)));
        w.Db.LabellerVersionRecords.Remove(w.Record);
        w.Db.LabellerVersionRecords.Add(new LabellerVersionRecord { Source = w.Source, LabellerVersion = "v1", PromptHash = hash, CreatedAt = Now });
        await w.Db.SaveChangesAsync();

        var status = await StatusAsync(w);

        Assert.False(status.OurLabels.PromptDrift);
        Assert.True(status.OurLabels.VersionRecorded);
        Assert.DoesNotContain(LabellingStatusReader.PromptDriftWarning, status.Warnings);
    }

    [Fact]
    public async Task PromptDrift_VersionNeverRan_IsNotReported()
    {
        var w = new LabelCheckWorld();
        w.Db.LabellerVersionRecords.Remove(w.Record);
        await w.Db.SaveChangesAsync();

        var labels = (await StatusAsync(w)).OurLabels;

        Assert.False(labels.PromptDrift);
        Assert.False(labels.VersionRecorded);
    }

    [Fact]
    public async Task CallsToday_CountsOnlyTodaysCallsOnTheActiveSource()
    {
        var w = new LabelCheckWorld();
        w.Db.LabellingCalls.AddRange(
            new LabellingCall { At = Now, QuotaDay = Today, LabellerVersion = "v1", Source = DataSource.Fixture },
            new LabellingCall { At = Now, QuotaDay = Today, LabellerVersion = "v1", Source = DataSource.Fixture },
            new LabellingCall { At = Now.AddDays(-1), QuotaDay = Today.AddDays(-1), LabellerVersion = "v1", Source = DataSource.Fixture },
            new LabellingCall { At = Now, QuotaDay = Today, LabellerVersion = "v1", Source = DataSource.YouTubeApi });
        await w.Db.SaveChangesAsync();

        var labels = (await StatusAsync(w)).OurLabels;

        Assert.Equal((2, 2000, "v1", true), (labels.CallsToday, labels.MaxCallsPerDay, labels.LabellerVersion, labels.Enabled));
    }

    [Fact]
    public async Task Channels_EnrolledChannelsGetTheSlice5Rule()
    {
        var w = new LabelCheckWorld();
        void Labels(CohortStatus status, params Guid?[] formats)
        {
            var ch = w.AddChannel(status);
            foreach (var f in formats)
            {
                w.AddVideo(ch, format: f, none: f is null);
            }
        }

        Labels(CohortStatus.Enrolled, w.A.Id, w.A.Id, w.B.Id);   // assigned alpha, the stratum: no mismatch
        Labels(CohortStatus.Enrolled, w.B.Id, w.B.Id, w.B.Id);   // assigned beta, found by the alpha search
        Labels(CohortStatus.Enrolled, null, null, w.A.Id);       // mostly "none of these"
        Labels(CohortStatus.Enrolled, w.A.Id, w.B.Id, null);     // no majority
        Labels(CohortStatus.Enrolled, w.A.Id, w.A.Id);           // too few
        Labels(CohortStatus.Rejected, w.A.Id, w.A.Id, w.A.Id);   // not enrolled: not counted
        var withVanished = w.AddChannel();
        w.AddVideo(withVanished);
        w.AddVideo(withVanished);
        w.AddVideo(withVanished).Status = VideoTrackingStatus.Vanished; // its label still counts towards the channel
        await w.Db.SaveChangesAsync();

        var c = (await StatusAsync(w)).OurLabels.Channels;

        Assert.Equal(new ChannelFormatsDto(Assigned: 3, None: 1, Mixed: 1, TooFewLabels: 1, StratumMismatch: 1), c);
    }

    [Fact]
    public async Task Checks_OpenShowsProgressOnlyAndClosedShowGates()
    {
        var w = new LabelCheckWorld();
        w.AddLabelledChannels(2);
        var closed = (await w.CreateOkAsync()).Id;
        await w.AnswerAllAsync(closed);
        await w.CloseAsync(closed);
        w.Settings = Settings() with { Now = Now.AddDays(1) };
        var open = (await w.CreateOkAsync()).Id;
        await w.AnswerAsync(open, 1, "alpha");
        w.Db.LabelCheckSamples.Add(new LabelCheckSample { LabellerVersion = "v0", Source = DataSource.Fixture, CreatedAt = Now });
        await w.Db.SaveChangesAsync();

        var checks = (await StatusAsync(w)).OurLabels.Checks;

        Assert.Equal(2, checks.Samples); // the other version's sample is not this version's check
        Assert.Equal(new LabelCheckProgressDto(open, 2, 1), checks.Open);
        var c = Assert.Single(checks.Closed);
        Assert.Equal((closed, LabelCheckGate.NotOnRealData), (c.Id, c.Gate));
    }
}
