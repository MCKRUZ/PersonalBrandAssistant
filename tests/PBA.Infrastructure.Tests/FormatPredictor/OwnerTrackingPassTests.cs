using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Slice 8 plan, 4.2: the owner's channel is tracked by the study's code under the owner source and its own step names.
// Every owner channel starts with no uploads, which no study channel ever does, and YouTube's answer for an empty
// uploads list is unverified, so both answers must count as a checked day: "never started" must never look like
// poorly watched. Rows take their source from the channel, never from the client.
public class OwnerTrackingPassTests
{
    private static readonly DateTimeOffset Now = EnrolmentTestHarness.Start;
    private static readonly Guid Stratum = new("aaaaaaaa-0000-0000-0000-000000000081");
    private const string OwnerId = "FIXTURE_UCowner";
    private const string StudyId = "FIXTURE_UCstudy";

    private static SyntheticWorld World(IReadOnlyList<SyntheticVideo> ownerVideos) => SyntheticWorld.FromChannels([
        new SyntheticChannel(OwnerId, "FIXTURE_UUowner", Now.AddDays(-30), 0, ["ownerq"], null, ownerVideos),
        new SyntheticChannel(StudyId, "FIXTURE_UUstudy", Now.AddDays(-400), 100, ["studyq"], null,
            [new SyntheticVideo("FIXTURE_vstudy", Now.AddDays(1), 5_000)]),
    ]);

    // The rows registration writes (RegisterOwnerChannel), and one study channel enrolled the same moment.
    private static void SeedRegistered(CollectorPassHarness h)
    {
        foreach (var (id, playlist, source) in new[]
                 {
                     (OwnerId, "FIXTURE_UUowner", DataSource.OwnerFixture), (StudyId, "FIXTURE_UUstudy", DataSource.Fixture),
                 })
        {
            var channel = new CohortChannel
            {
                ChannelId = id, StratumFormatId = Stratum, FirstFoundAt = Now, EnrolledAt = Now, LastConfirmedAt = Now,
                Status = CohortStatus.Enrolled, AgeAtEnrolmentDays = 0, UploadsSeenAtEnrolment = 0, UploadsPerWeekAtEnrolment = 0,
                Source = source,
            };
            h.Seed(channel, new CohortChannelMetadata
            {
                CohortChannelId = channel.Id, AccountCreatedAt = Now.AddDays(-30), UploadsPlaylistId = playlist, RefreshedAt = Now,
                Source = source,
            });
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnerChannel_WithNoUploads_GetsACheckedDayEachPass_EitherAnswer(bool notFound)
    {
        await using var h = new CollectorPassHarness(World([]), behaviour: new FixtureSourceBehaviour { EmptyUploadsListNotFound = notFound });
        SeedRegistered(h);

        await h.PassAsync();
        await h.PassDailyAsync(5);

        var owner = h.All<CohortChannel>().Single(c => c.ChannelId == OwnerId);
        var tracking = h.All<CohortChannelTracking>().Single(t => t.CohortChannelId == owner.Id);
        Assert.Equal(CohortStatus.Enrolled, owner.Status);
        Assert.Equal(6, tracking.UploadsChecksSucceeded);
        Assert.Equal(DataSource.OwnerFixture, tracking.Source);
        Assert.Null(tracking.WindowClosedAt);
    }

    [Fact]
    public async Task OwnerChannel_FirstVideo_IsTrackedUnderTheOwnerSource_ByTheOwnerSteps()
    {
        var video = new SyntheticVideo("FIXTURE_vowner", Now.AddDays(2), 50_000);
        await using var h = new CollectorPassHarness(World([video]));
        SeedRegistered(h);

        await h.PassAsync();
        await h.PassDailyAsync(17);

        var owner = h.All<CohortChannel>().Single(c => c.ChannelId == OwnerId);
        var row = h.All<CohortVideo>().Single(v => v.VideoId == video.VideoId);
        Assert.Equal((owner.Id, DataSource.OwnerFixture), (row.CohortChannelId, row.Source));
        Assert.Contains(h.All<CohortVideoOutcome>(), o => o.CohortVideoId == row.Id && o.Day == 14 && o.Source == DataSource.OwnerFixture);
        Assert.All(h.All<CohortVideo>().Where(v => v.CohortChannelId != owner.Id), v => Assert.Equal(DataSource.Fixture, v.Source));
        Assert.DoesNotContain(h.All<CohortChannel>(), c => c.ChannelId == OwnerId && c.Source == DataSource.Fixture);

        var steps = h.All<CollectorStepRun>();
        Assert.Contains(steps, s => s.Step == CollectorStepNames.OwnerTracking && s.Ending == StepOutcome.Finished && s.Done > 0);
        Assert.Contains(steps, s => s.Step == CollectorStepNames.OwnerScoring);
        Assert.Contains(h.All<QuotaLedgerEntry>(), e => e.Step == CollectorStepNames.OwnerTracking);
    }

    // Slice 8 plan 4.1: the owner's channel ID lives only in the database, never in logs. The owner's rows go
    // through the study's tracking, sweep and vanish code, whose warnings once named the YouTube channel or video.
    // This plants each warning those paths can give an owner row and checks that no log line carries an owner ID.
    [Fact]
    public async Task OwnerChannel_TrackedThroughEveryWarning_NeverPutsItsIdsInTheLogs()
    {
        var logs = new CapturingLoggerProvider();
        SyntheticVideo[] videos =
        [
            new("FIXTURE_vownerskew", Now.AddDays(1), 50_000) { ListedPublishSkew = TimeSpan.FromHours(6) },
            new("FIXTURE_vownergone", Now.AddDays(1), 50_000) { VanishedAt = Now.AddDays(4) },
        ];
        var world = SyntheticWorld.FromChannels([
            new SyntheticChannel(OwnerId, "FIXTURE_UUowner", Now.AddDays(-30), 0, ["ownerq"], Now.AddDays(12), videos),
            new SyntheticChannel("FIXTURE_UCownerbare", "FIXTURE_UUownerbare", Now.AddDays(-30), 0, ["ownerq"], null, []),
            new SyntheticChannel(StudyId, "FIXTURE_UUstudy", Now.AddDays(-400), 100, ["studyq"], null,
                [new SyntheticVideo("FIXTURE_vstudy", Now.AddDays(1), 5_000)]),
        ]);
        await using var h = new CollectorPassHarness(world, logs: logs);
        SeedRegistered(h);
        // Registered without its metadata row, so tracking skips its uploads check with a warning.
        h.Seed(new CohortChannel
        {
            ChannelId = "FIXTURE_UCownerbare", StratumFormatId = Stratum, FirstFoundAt = Now, EnrolledAt = Now, LastConfirmedAt = Now,
            Status = CohortStatus.Enrolled, AgeAtEnrolmentDays = 0, UploadsSeenAtEnrolment = 0, UploadsPerWeekAtEnrolment = 0,
            Source = DataSource.OwnerFixture,
        });

        await h.PassAsync();
        await h.PassDailyAsync(30);

        var owner = h.All<CohortChannel>().Single(c => c.ChannelId == OwnerId);
        Assert.Equal(CohortStatus.Vanished, owner.Status);
        Assert.Contains(h.All<CohortVideo>(), v => v.VideoId == "FIXTURE_vownergone" && v.Status == VideoTrackingStatus.Vanished);
        string[] ownerIds = [OwnerId, "FIXTURE_UUowner", "FIXTURE_UCownerbare", "FIXTURE_UUownerbare", "FIXTURE_vownerskew", "FIXTURE_vownergone"];
        var warnings = logs.Lines.Where(l => !l.StartsWith("Information", StringComparison.Ordinal) || l.Contains("vanished", StringComparison.Ordinal)).ToList();
        Assert.True(warnings.Count >= 4, string.Join("\n", warnings));
        Assert.All(logs.Lines, line => Assert.DoesNotContain(ownerIds, id => line.Contains(id, StringComparison.Ordinal)));
    }

    // The per-key save-failure logs take a YouTube ID as their key; the planted run above never fails a save.
    [Theory]
    [InlineData(DataSource.OwnerFixture)]
    [InlineData(DataSource.OwnerYouTubeApi)]
    public void SaveFailureLogKey_OwnerRun_NeverNamesTheYouTubeId(DataSource source) =>
        Assert.Equal("an owner row", TrackingStep.LoggedKey(source, "FIXTURE_vownergone"));

    [Fact]
    public void SaveFailureLogKey_StudyRun_KeepsTheKeyForDiagnosis() =>
        Assert.Equal("FIXTURE_vstudy", TrackingStep.LoggedKey(DataSource.Fixture, "FIXTURE_vstudy"));

    // Independence (plan section 8): an owner read that fails leaves the owner's work unanswered, as a failed batch
    // does for the study, and the study's own tracking still runs and answers.
    [Fact]
    public async Task OwnerReadFailing_DoesNotStopTheStudyPass()
    {
        var video = new SyntheticVideo("FIXTURE_vowner", Now.AddDays(1), 50_000);
        await using var h = new CollectorPassHarness(World([video]), behaviour: new FixtureSourceBehaviour
        {
            FailingVideoIds = new HashSet<string>(StringComparer.Ordinal) { video.VideoId },
        });
        SeedRegistered(h);

        await h.PassAsync();
        await h.PassDailyAsync(3);

        var steps = h.All<CollectorStepRun>();
        var log = string.Join(" | ", steps.OrderBy(s => s.EndedAt).Select(s => $"{s.Step}:{s.Ending}:{s.Due}/{s.Done}"));
        Assert.True(steps.Any(s => s.Step == CollectorStepNames.OwnerTracking && s.Done < s.Due), log);
        Assert.True(steps.Any(s => s.Step == CollectorStepNames.Tracking && s.Ending == StepOutcome.Finished && s.Done > 0), log);
        Assert.Contains(h.All<CohortVideo>(), v => v.VideoId == "FIXTURE_vstudy" && v.Source == DataSource.Fixture);
    }
}
