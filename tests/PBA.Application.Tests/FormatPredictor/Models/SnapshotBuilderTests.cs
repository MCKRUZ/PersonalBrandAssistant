using PBA.Application.Features.FormatPredictor.Models;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.Models.ModelTestData;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>Slice 7 plan 3.1 and 3.2: a feature record reads only what was known by its fixed cut-offs.</summary>
public class SnapshotBuilderTests
{
    private static readonly CohortChannel Channel = new()
    {
        ChannelId = "FIXTURE_c1", StratumFormatId = F1, Status = CohortStatus.Enrolled, FirstFoundAt = T0, EnrolledAt = T0,
        AgeAtEnrolmentDays = 10, UploadsSeenAtEnrolment = 2, UploadsPerWeekAtEnrolment = 1.0, Source = DataSource.Fixture,
    };

    // SettleBy is publish + reading day 14 + tolerance 2, so the publish basis is SettleBy - 16 days.
    private static CohortVideo Video(int publishedDay, int seenDay, bool shorts = false) => new()
    {
        Id = Guid.NewGuid(), VideoId = $"FIXTURE_v{publishedDay}", CohortChannelId = Channel.Id, FirstSeenAt = T0.AddDays(seenDay),
        SettleBy = T0.AddDays(publishedDay + 16), EarlySettleBy = T0.AddDays(publishedDay + 9), LikelyShort = shorts,
        Source = DataSource.Fixture,
    };

    private static VideoLabel Label(CohortVideo v, double labelledDay, string version = "v1") => new()
    {
        Id = Guid.NewGuid(), CohortVideoId = v.Id, LabellerVersion = version, RequestedModel = "m", PromptHash = "h",
        FirstAttemptAt = T0, LabelledAt = T0.AddDays(labelledDay), StoryType = StoryType.HowTo, Source = DataSource.Fixture,
    };

    private static CohortVideoOutcome Day7(CohortVideo v, int publishedDay, double settledDay, bool reached) => new()
    {
        CohortVideoId = v.Id, Day = 7, DueAt = T0.AddDays(publishedDay + 7), SettledAt = T0.AddDays(settledDay),
        Status = ReadingStatus.OnTime, ReachedLevel1 = reached, ReachedLevel2 = false, Source = DataSource.Fixture,
    };

    [Fact]
    public void Build_WrittenLateAfterMoreDataArrived_MatchesTheRecordWrittenOnTime()
    {
        var early = Video(publishedDay: 2, seenDay: 3);
        var onTime = new SnapshotInputs(Channel, [early], [Label(early, 10)], [Day7(early, 2, 9.5, true)]);
        // 30 days later: a video seen after the as-of time, a label written after the wait, a reading settled after it.
        var later = Video(publishedDay: 20, seenDay: 31);
        var late = new SnapshotInputs(Channel, [early, later], [Label(early, 10), Label(early, 40, "v2"), Label(later, 24)],
            [Day7(early, 2, 9.5, true), Day7(later, 20, 45, true)]);

        foreach (var kind in new[] { FormatModelKind.A, FormatModelKind.B })
        {
            var a = ModelJson.Write(SnapshotBuilder.Build(onTime, kind, Rules));
            var b = ModelJson.Write(SnapshotBuilder.Build(late, kind, Rules));
            Assert.Equal(a.Replace(early.Id.ToString(), "E"), b.Replace(early.Id.ToString(), "E"));
        }
    }

    [Fact]
    public void Build_CountsAtMostThreeVideosPublishedByDay21_EarliestFirst()
    {
        var videos = new[] { Video(15, 16), Video(1, 2), Video(22, 23), Video(5, 6), Video(9, 10) };

        var f = SnapshotBuilder.Build(new SnapshotInputs(Channel, videos, [], []), FormatModelKind.A, Rules);

        Assert.Equal([videos[1].Id, videos[3].Id, videos[4].Id], f.Videos.Select(v => v.VideoId));
        Assert.Equal((F1, 2, 1.0, 10), (f.FormatId, f.UploadsSeen!.Value, f.UploadsPerWeek!.Value, f.AgeDays!.Value));
    }

    [Fact]
    public void Build_ReadsDay7FlagsForModelBOnly()
    {
        var v = Video(2, 3);
        var inputs = new SnapshotInputs(Channel, [v], [], [Day7(v, 2, 9.5, true)]);

        Assert.Null(SnapshotBuilder.Build(inputs, FormatModelKind.A, Rules).Videos[0].Day7Level1);
        Assert.True(SnapshotBuilder.Build(inputs, FormatModelKind.B, Rules).Videos[0].Day7Level1);
    }

    [Fact]
    public void Build_VideoRemovedBeforeItsDay7Deadline_CountsAsVanished()
    {
        var v = Video(2, 3);
        var removed = new CohortVideo
        {
            Id = v.Id, VideoId = v.VideoId, CohortChannelId = v.CohortChannelId, FirstSeenAt = v.FirstSeenAt, SettleBy = v.SettleBy,
            EarlySettleBy = v.EarlySettleBy, AbsentSince = T0.AddDays(5), VanishedAt = T0.AddDays(8), Source = DataSource.Fixture,
        };
        var row = new CohortVideoOutcome
        {
            CohortVideoId = v.Id, Day = 7, DueAt = T0.AddDays(9), SettledAt = T0.AddDays(9), Status = ReadingStatus.Missing,
            Source = DataSource.Fixture,
        };

        var f = SnapshotBuilder.Build(new SnapshotInputs(Channel, [removed], [], [row]), FormatModelKind.B, Rules);

        Assert.True(f.Videos[0].VanishedBeforeDay7);
    }

    [Theory]
    [InlineData(28, false)]
    [InlineData(29, false)]
    [InlineData(29.5, true)]
    public void IsLate_MoreThanADayAfterTheWait(double writtenDay, bool late) =>
        Assert.Equal(late, SnapshotBuilder.IsLate(T0.AddDays(21), T0.AddDays(writtenDay), Rules));
}
