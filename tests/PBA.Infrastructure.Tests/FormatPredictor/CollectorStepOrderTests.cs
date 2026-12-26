using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Work with hard deadlines (tracking's day-14 readings, the sweep's re-checks before the 30-day retention clocks)
// runs before enrolment and labelling, which can wait; labelling goes last so a pass labels the videos it just
// found. The owner's own steps (slice 8 plan, 4.2) come first: they cost a few units, and a study day that runs
// out of quota must not leave the owner unread. The order is the production DI order, so these resolve it.
public class CollectorStepOrderTests
{
    private static readonly DateTimeOffset Now = EnrolmentTestHarness.Start;
    private static readonly Guid Stratum = new("aaaaaaaa-0000-0000-0000-000000000017");

    [Fact]
    public async Task Collector_StepOrder_IsOwnerStepsThenDiscoveryTrackingSweepEnrolmentLabellingModelling()
    {
        await using var h = new CollectorPassHarness(SyntheticWorld.FromChannels([]));

        var steps = h.Steps();

        Assert.Equal([typeof(OwnerTrackingStep), typeof(OwnerExistenceSweepStep), typeof(OwnerScoringStep), typeof(DiscoveryStep), typeof(TrackingStep), typeof(ExistenceSweepStep), typeof(EnrolmentEvaluator),
            typeof(LabellingStep), typeof(ModellingStep)],
            steps.Select(s => s.GetType()));
        Assert.Equal(["OwnerTracking", "OwnerExistenceSweep", "OwnerScoring", "Discovery", "Tracking", "ExistenceSweep", "Enrolment", "Labelling", "Modelling"], steps.Select(s => s.Name));
    }

    [Fact]
    public async Task Collector_PassRunsStepsInOrder()
    {
        var tracked = new SyntheticVideo("FIXTURE_vtracked", Now.AddDays(-14).AddHours(1), 5_000);
        var finished = new SyntheticVideo("FIXTURE_vfinished", Now.AddDays(-40), 5_000);
        var world = SyntheticWorld.FromChannels([
            new SyntheticChannel("FIXTURE_UCenrolled", "FIXTURE_UUenrolled", Now.AddDays(-400), 100, ["q"], null, [tracked, finished]),
            EnrolmentTestHarness.Channel("cand"),
        ]);
        await using var h = new CollectorPassHarness(world);
        SeedEnrolledWorld(h, tracked, finished);

        Assert.Equal(CollectorPassOutcome.Ran, await h.PassAsync());

        var log = h.Recording.Log.ToList();
        var trackingStats = log.FindIndex(e => e.StartsWith("stats:", StringComparison.Ordinal) && e.Contains(tracked.VideoId));
        var sweepStats = log.FindIndex(e => e.StartsWith("stats:", StringComparison.Ordinal) && e.Contains(finished.VideoId));
        var enrolment = log.FindIndex(e => e.StartsWith("channels:", StringComparison.Ordinal) && e.Contains("FIXTURE_UCcand"));
        Assert.True(trackingStats >= 0 && sweepStats > trackingStats, string.Join(" | ", log));
        Assert.True(enrolment > 0, string.Join(" | ", log));
        Assert.Contains(log.Take(enrolment), e => e.StartsWith("uploads:", StringComparison.Ordinal));
        Assert.Contains(log.Take(enrolment), e => e == "channels:FIXTURE_UCenrolled");
        Assert.All(log.Skip(enrolment + 1), e => Assert.DoesNotContain("enrolled", e, StringComparison.Ordinal));
    }

    // An enrolled channel stale for the sweep, a tracked video inside its day-14 tolerance, a finished video whose
    // confirmation is 26 days old, and one candidate for enrolment.
    private static void SeedEnrolledWorld(CollectorPassHarness h, SyntheticVideo tracked, SyntheticVideo finished)
    {
        var t = h.Options.CurrentValue.Tracking.ToThresholds();
        var channel = new CohortChannel
        {
            ChannelId = "FIXTURE_UCenrolled", StratumFormatId = Stratum, FirstFoundAt = Now.AddDays(-50),
            Status = CohortStatus.Enrolled, EnrolledAt = Now.AddDays(-49), LastConfirmedAt = Now.AddDays(-26),
            Source = DataSource.Fixture,
        };
        var metadata = new CohortChannelMetadata
        {
            CohortChannelId = channel.Id, AccountCreatedAt = Now.AddDays(-400), UploadsPlaylistId = "FIXTURE_UUenrolled",
            RefreshedAt = Now.AddDays(-26), Source = DataSource.Fixture,
        };
        var trackedRow = new CohortVideo
        {
            VideoId = tracked.VideoId, CohortChannelId = channel.Id, FirstSeenAt = tracked.PublishedAt,
            Status = VideoTrackingStatus.Tracking, Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(trackedRow, tracked.PublishedAt, t);
        var finishedRow = new CohortVideo
        {
            VideoId = finished.VideoId, CohortChannelId = channel.Id, FirstSeenAt = finished.PublishedAt,
            Status = VideoTrackingStatus.Finished, LastConfirmedAt = Now.AddDays(-26), Source = DataSource.Fixture,
        };
        VideoSettler.ApplyDeadlines(finishedRow, finished.PublishedAt, t);
        h.Seed(channel, metadata, trackedRow, finishedRow, EnrolmentTestHarness.Candidate("FIXTURE_UCcand", Stratum));
    }
}
