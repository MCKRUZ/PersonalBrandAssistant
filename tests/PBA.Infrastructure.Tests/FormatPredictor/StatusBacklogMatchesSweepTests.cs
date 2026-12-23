using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.TrackingTestHarness;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The status report's existence backlog (Application) restates the sweep's selection (Infrastructure) because
// the Application layer cannot call the sweep. If the two drift, the owner reads "nothing overdue" while rows age
// toward the retention clocks, or chases a backlog the sweep will never work. Each case seeds one row on one
// side of one clause, on data the two are meant to agree on (finished, non-absent videos), and checks the status
// counts it exactly when the sweep requests it.
public class StatusBacklogMatchesSweepTests
{
    private const string TargetVideo = "FIXTURE_vt";
    private const string TargetChannel = "FIXTURE_UCt";

    private readonly ExistenceSweepTestRows _rows = new();

    private TrackingTestHarness H => _rows.H;

    private DateTimeOffset Edge => ExistenceSweepStep.CutoffFor(Start, H.T);

    private DateTimeOffset Older => Edge.AddMinutes(-1);

    private static readonly DateTimeOffset Fresh = Start.AddDays(-1);

    public static TheoryData<string, bool, bool, bool> Cases() => new()
    {
        // case, stats requested, details requested, channel requested
        { "ConfirmedAtEdge", false, false, false },
        { "ConfirmedOlder", true, false, false },
        { "NeverConfirmedFirstSeenAtEdge", false, false, false },
        { "NeverConfirmedFirstSeenOlder", true, false, false },
        { "NoMetadataFirstSeenAtEdge", false, false, false },
        { "NoMetadataFirstSeenOlder", true, false, false },
        { "MetadataAtEdge", false, false, false },
        { "MetadataOlder", true, false, false },
        { "SnapshotToday", false, false, false },
        { "VanishedVideo", false, false, false },
        { "TrackingVideoConfirmedOlder", true, false, false },
        { "OtherSourceVideo", false, false, false },
        { "FlagsAtEdge", false, false, false },
        { "FlagsOlder", false, true, false },
        { "TextAtEdge", false, false, false },
        { "TextOlder", false, true, false },
        { "TextMissing", false, true, false },
        { "NoFlagsRowTextOlder", false, false, false },
        { "VideoOfCandidateChannel", false, false, false },
        { "VideoOfVanishedChannel", false, false, false },
        { "ChannelConfirmedAtEdge", false, false, false },
        { "ChannelConfirmedOlder", false, false, true },
        { "ChannelNeverConfirmed", false, false, true },
        { "ChannelMetadataAtEdge", false, false, false },
        { "ChannelMetadataOlder", false, false, true },
        { "ChannelMetadataMissing", false, false, true },
        { "ChannelCheckedToday", false, false, false },
        { "ChannelCheckedYesterday", false, false, true },
        { "CandidateChannel", false, false, false },
        { "VanishedChannel", false, false, false },
        { "RejectedAfterEnrolment", false, false, true },
        { "OtherSourceChannel", false, false, false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Status_Backlog_MatchesSweepSelection(string scenario, bool stats, bool details, bool channel)
    {
        var parent = Channel("FIXTURE_UCa", Fresh, Fresh);
        Arrange(scenario, parent);
        var source = new RecordingPublicChannelDataSource(H.Fixture(World(TrackingTestHarness.Channel("a"))));

        var backlog = await BacklogAsync();
        await _rows.SweepAsync(source);

        // Non-vacuous: each case sits on the side of its clause it names.
        Assert.Equal(Expected(stats, TargetVideo), Requested(source.StatsBatches));
        Assert.Equal(Expected(details, TargetVideo), Requested(source.DetailsBatches));
        Assert.Equal(Expected(channel, TargetChannel), Requested(source.ChannelBatches));

        // The drift check: the status counts the target exactly when the sweep requested it.
        Assert.Equal(Requested(source.StatsBatches), Expected(backlog.VideoConfirmation + backlog.VideoMetadata > 0, TargetVideo));
        Assert.Equal(Requested(source.DetailsBatches), Expected(backlog.VideoFlags + backlog.VideoText > 0, TargetVideo));
        Assert.Equal(Requested(source.ChannelBatches),
            Expected(backlog.ChannelConfirmation + backlog.ChannelMetadata > 0, TargetChannel));
    }

    private void Arrange(string scenario, CohortChannel parent)
    {
        switch (scenario)
        {
            case "ConfirmedAtEdge": Video(parent, Start.AddDays(-40), Edge, Fresh); break;
            case "ConfirmedOlder": Video(parent, Start.AddDays(-40), Older, Fresh); break;
            case "NeverConfirmedFirstSeenAtEdge": Video(parent, Edge, null, Fresh); break;
            case "NeverConfirmedFirstSeenOlder": Video(parent, Older, null, Fresh); break;
            case "NoMetadataFirstSeenAtEdge": Video(parent, Edge, Fresh, null); break;
            case "NoMetadataFirstSeenOlder": Video(parent, Older, Fresh, null); break;
            case "MetadataAtEdge": Video(parent, Start.AddDays(-40), Fresh, Edge); break;
            case "MetadataOlder": Video(parent, Start.AddDays(-40), Fresh, Older); break;
            case "SnapshotToday":
                var read = Video(parent, Start.AddDays(-40), Older, Fresh);
                H.Seed(new CohortVideoSnapshot
                {
                    CohortVideoId = read.Id, CapturedOn = QuotaDay.For(Start), Views = 1, CapturedAt = Start.AddHours(-1),
                    Source = DataSource.Fixture,
                });
                break;
            case "VanishedVideo": Video(parent, Older, Older, Older, Older, Older, VideoTrackingStatus.Vanished); break;
            case "TrackingVideoConfirmedOlder":
                Video(parent, Start.AddDays(-40), Older, Fresh, status: VideoTrackingStatus.Tracking);
                break;
            case "OtherSourceVideo": Video(parent, Older, Older, Older, Older, Older, source: DataSource.YouTubeApi); break;
            case "FlagsAtEdge": Video(parent, Start.AddDays(-40), Fresh, Fresh, Edge, Fresh); break;
            case "FlagsOlder": Video(parent, Start.AddDays(-40), Fresh, Fresh, Older, Fresh); break;
            case "TextAtEdge": Video(parent, Start.AddDays(-40), Fresh, Fresh, Fresh, Edge); break;
            case "TextOlder": Video(parent, Start.AddDays(-40), Fresh, Fresh, Fresh, Older); break;
            case "TextMissing": Video(parent, Start.AddDays(-40), Fresh, Fresh, Fresh, null); break;
            case "NoFlagsRowTextOlder": Video(parent, Start.AddDays(-40), Fresh, Fresh, null, Older); break;
            case "VideoOfCandidateChannel":
                Video(Channel(TargetChannel, Older, Older, CohortStatus.Candidate, enrolled: false), Older, Older, Older, Older, Older);
                break;
            case "VideoOfVanishedChannel":
                Video(Channel(TargetChannel, Older, Older, CohortStatus.Vanished), Older, Older, Older, Older, Older);
                break;
            default: ArrangeChannel(scenario); break;
        }
    }

    private void ArrangeChannel(string scenario)
    {
        switch (scenario)
        {
            case "ChannelConfirmedAtEdge": Channel(TargetChannel, Edge, Fresh); break;
            case "ChannelConfirmedOlder": Channel(TargetChannel, Older, Fresh); break;
            case "ChannelNeverConfirmed": Channel(TargetChannel, null, Fresh); break;
            case "ChannelMetadataAtEdge": Channel(TargetChannel, Fresh, Edge); break;
            case "ChannelMetadataOlder": Channel(TargetChannel, Fresh, Older); break;
            case "ChannelMetadataMissing": Channel(TargetChannel, Fresh, null); break;
            case "ChannelCheckedToday": CheckedOn(Channel(TargetChannel, Older, Older), QuotaDay.For(Start)); break;
            case "ChannelCheckedYesterday": CheckedOn(Channel(TargetChannel, Older, Older), QuotaDay.For(Start).AddDays(-1)); break;
            case "CandidateChannel": Channel(TargetChannel, Older, Older, CohortStatus.Candidate, enrolled: false); break;
            case "VanishedChannel": Channel(TargetChannel, Older, Older, CohortStatus.Vanished); break;
            case "RejectedAfterEnrolment": Channel(TargetChannel, Older, Older, CohortStatus.Rejected); break;
            case "OtherSourceChannel": Channel("UCt", Older, Older, source: DataSource.YouTubeApi); break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown case.");
        }
    }

    private async Task<ExistenceBacklogDto> BacklogAsync()
    {
        await using var db = H.Factory.CreateDbContext();
        var handler = new GetFormatPredictorStatus.Handler(db, new FormatPredictorSettingsReader(H.Options, H.Clock),
            new RetentionHealth(db, H.Clock));
        var result = await handler.Handle(new GetFormatPredictorStatus.Query(), CancellationToken.None);
        Assert.True(result.IsSuccess);
        return result.Value!.Tracking.ExistenceBacklog;
    }

    private static List<string> Requested(List<IReadOnlyList<string>> batches) => [.. batches.SelectMany(b => b).Distinct()];

    private static List<string> Expected(bool due, string id) => due ? [id] : [];

    private CohortChannel Channel(string channelId, DateTimeOffset? confirmed, DateTimeOffset? metadataAt,
        CohortStatus status = CohortStatus.Enrolled, bool enrolled = true, DataSource source = DataSource.Fixture)
    {
        var channel = new CohortChannel
        {
            ChannelId = channelId, StratumFormatId = Stratum, FirstFoundAt = Start.AddDays(-51), Status = status,
            EnrolledAt = enrolled ? Start.AddDays(-50) : null, LastConfirmedAt = confirmed, Source = source,
        };
        H.Seed(channel);
        if (metadataAt is { } m)
        {
            H.Seed(new CohortChannelMetadata
            {
                CohortChannelId = channel.Id, AccountCreatedAt = Start.AddDays(-400), UploadsPlaylistId = "UU" + channelId,
                RefreshedAt = m, Source = source,
            });
        }

        return channel;
    }

    private void CheckedOn(CohortChannel channel, DateOnly day) => H.Seed(new CohortChannelTracking
    {
        CohortChannelId = channel.Id, StartedAt = Start.AddDays(-50), Source = channel.Source, LastChannelCheckOn = day,
    });

    /// <summary>The target video; each optional row is seeded only when its clock is given.</summary>
    private CohortVideo Video(CohortChannel channel, DateTimeOffset firstSeenAt, DateTimeOffset? confirmed,
        DateTimeOffset? metadataAt, DateTimeOffset? flagsAt = null, DateTimeOffset? textAt = null,
        VideoTrackingStatus status = VideoTrackingStatus.Finished, DataSource source = DataSource.Fixture)
    {
        var video = new CohortVideo
        {
            VideoId = TargetVideo, CohortChannelId = channel.Id, FirstSeenAt = firstSeenAt, Status = status,
            LastConfirmedAt = confirmed, Source = source,
        };
        var rows = new List<object> { video };
        if (metadataAt is { } m)
        {
            rows.Add(new CohortVideoMetadata { CohortVideoId = video.Id, PublishedAt = firstSeenAt, DurationSeconds = 600,
                RefreshedAt = m, Source = source });
        }

        if (flagsAt is { } f)
        {
            rows.Add(new CohortVideoFlags { CohortVideoId = video.Id, CategoryId = "1", RefreshedAt = f, Source = source });
        }

        if (textAt is { } t)
        {
            rows.Add(new CohortVideoText { CohortVideoId = video.Id, Title = "old", RefreshedAt = t, Source = source });
        }

        H.Seed([.. rows]);
        return video;
    }
}
