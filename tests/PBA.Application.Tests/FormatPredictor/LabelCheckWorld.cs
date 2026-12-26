using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor;

/// <summary>A labelled cohort for the hand-check tests: two active formats and one switched off since the version
/// ran, all three in the version's record.</summary>
internal sealed class LabelCheckWorld
{
    public ApplicationDbContext Db { get; } = CreateContext();
    public FormatDefinition A { get; } = Format("alpha");
    public FormatDefinition B { get; } = Format("beta");
    public FormatDefinition Retired { get; } = Format("gamma", active: false);
    public DataSource Source { get; }
    public FormatPredictorSettingsView Settings { get; set; }
    private readonly Mock<IFormatPredictorSettingsReader> _reader = new();

    public LabelCheckWorld(DataSource source = DataSource.Fixture, int checkSize = 100)
    {
        Source = source;
        Settings = GetFormatPredictorStatusHandlerTests.Settings(source: (FormatPredictorSource)source,
            labelling: Labelling(checkSize: checkSize));
        _reader.Setup(r => r.Read()).Returns(() => Settings);
        Db.FormatDefinitions.AddRange(A, B, Retired);
        Db.LabellerVersionRecords.Add(new LabellerVersionRecord
        {
            Source = source, LabellerVersion = "v1", CreatedAt = Now.AddDays(-5), PromptHash = "hash",
            FormatIds = [A.Id, B.Id, Retired.Id],
        });
        Db.SaveChanges();
    }

    public LabellerVersionRecord Record => Db.LabellerVersionRecords.Single();

    public CohortChannel AddChannel(CohortStatus status = CohortStatus.Enrolled)
    {
        var channel = Channel(A.Id, status, Source);
        Db.CohortChannels.Add(channel);
        Db.SaveChanges();
        return channel;
    }

    /// <summary>A video with text, metadata and flags, labelled as asked. format null with none false and failed
    /// false means "none of these" only when none is true; failed gives an exhausted label.</summary>
    public CohortVideo AddVideo(CohortChannel channel, Guid? format = null, bool none = false, bool failed = false,
        StoryType story = StoryType.Explainer, bool withText = true, bool pending = false, string? title = null,
        bool withLength = true)
    {
        var video = new CohortVideo
        {
            VideoId = "FIXTURE_V" + Guid.NewGuid().ToString("N")[..10], CohortChannelId = channel.Id,
            FirstSeenAt = Now.AddDays(-4), Status = VideoTrackingStatus.Tracking, Source = Source, LikelyShort = false,
        };
        Db.CohortVideos.Add(video);
        if (withText)
        {
            Db.CohortVideoText.Add(new CohortVideoText
            {
                CohortVideoId = video.Id, Title = title ?? "Title " + video.VideoId, RefreshedAt = Now.AddDays(-2), Source = Source,
            });
        }

        if (withLength)
        {
            Db.CohortVideoMetadata.Add(new CohortVideoMetadata { CohortVideoId = video.Id, DurationSeconds = 600, PublishedAt = Now.AddDays(-4), RefreshedAt = Now, Source = Source });
        }

        Db.CohortVideoFlags.Add(new CohortVideoFlags { CohortVideoId = video.Id, MadeForKids = false, CategoryId = "27", RefreshedAt = Now, Source = Source });
        Db.VideoLabels.Add(new VideoLabel
        {
            CohortVideoId = video.Id, LabellerVersion = "v1", RequestedModel = "fixture", PromptHash = "hash",
            FirstAttemptAt = Now.AddDays(-3), Source = Source, Calls = 1, Attempts = 1,
            LabelledAt = pending || failed ? null : Now.AddDays(-3), ExhaustedAt = failed ? Now.AddDays(-3) : null,
            FormatDefinitionId = pending || failed || none ? null : format ?? A.Id,
            IsNoneOfThese = !pending && !failed && none, StoryType = pending || failed ? null : story,
        });
        Db.SaveChanges();
        return video;
    }

    /// <summary>n channels with one video each, labelled alpha and Explainer.</summary>
    public void AddLabelledChannels(int n, int videosEach = 1)
    {
        for (var c = 0; c < n; c++)
        {
            var channel = AddChannel();
            for (var v = 0; v < videosEach; v++)
            {
                AddVideo(channel);
            }
        }
    }

    public Task<Result<LabelCheckSampleDto>> CreateAsync(int seed = 7) =>
        new CreateLabelCheckSample.Handler(Db, _reader.Object).Handle(new CreateLabelCheckSample.Command(seed), CancellationToken.None);

    public async Task<LabelCheckSampleDto> CreateOkAsync(int seed = 7)
    {
        var r = await CreateAsync(seed);
        if (!r.IsSuccess)
        {
            throw new InvalidOperationException(string.Join("; ", r.Errors));
        }

        return r.Value!;
    }

    public Task<Result<LabelCheckItemsDto>> ItemsAsync(Guid id) =>
        new GetLabelCheckItems.Handler(Db, _reader.Object).Handle(new GetLabelCheckItems.Query(id), CancellationToken.None);

    public Task<Result> AnswerAsync(Guid id, int position, string key, StoryType story = StoryType.Explainer) =>
        new AnswerLabelCheckItem.Handler(Db, _reader.Object)
            .Handle(new AnswerLabelCheckItem.Command(id, position, key, story), CancellationToken.None);

    public Task<Result<LabelCheckSampleDto>> CloseAsync(Guid id) =>
        new CloseLabelCheckSample.Handler(Db, _reader.Object).Handle(new CloseLabelCheckSample.Command(id), CancellationToken.None);

    public async Task<LabelCheckResultDto> ResultAsync(Guid id) =>
        (await new GetLabelCheckResult.Handler(Db).Handle(new GetLabelCheckResult.Query(id), CancellationToken.None)).Value!;

    public List<LabelCheckItem> Items(Guid id) => [.. Db.LabelCheckItems.Where(i => i.SampleId == id).OrderBy(i => i.Position)];

    public CohortVideo VideoOf(LabelCheckItem item) => Db.CohortVideos.Single(v => v.Id == item.CohortVideoId);

    /// <summary>Answers every answerable item with the given format and story type.</summary>
    public async Task AnswerAllAsync(Guid id, string key = "alpha", StoryType story = StoryType.Explainer)
    {
        foreach (var item in Items(id))
        {
            await AnswerAsync(id, item.Position, key, story);
        }
    }
}
