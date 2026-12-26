using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>Builds labelling and hand-check rows at exact ages. Instants are UTC, because Npgsql rejects other offsets.</summary>
internal static class LabellingTestData
{
    public const string Version = "v1";

    public static VideoLabel Label(CohortVideo video, DateTimeOffset firstAttemptAt, Guid? formatId = null,
        StoryType? storyType = StoryType.Explainer, string version = Version) => new()
    {
        CohortVideoId = video.Id, LabellerVersion = version, RequestedModel = "test/model", PromptHash = new string('a', 64),
        Calls = 1, FirstAttemptAt = firstAttemptAt, LastAttemptAt = firstAttemptAt,
        LabelledAt = formatId is null && storyType is null ? null : firstAttemptAt,
        FormatDefinitionId = formatId, IsNoneOfThese = formatId is null && storyType is not null, StoryType = storyType,
        Source = video.Source,
    };

    public static LabellerVersionRecord VersionRecord(DateTimeOffset createdAt, IReadOnlyList<Guid> formatIds,
        DataSource source = DataSource.Fixture, string version = Version) => new()
    {
        Source = source, LabellerVersion = version, CreatedAt = createdAt, PromptHash = new string('a', 64), FormatIds = formatIds,
    };

    public static LabellingCall Call(DateTimeOffset at, Guid videoId, DataSource source = DataSource.Fixture) => new()
    {
        At = at, QuotaDay = DateOnly.FromDateTime(at.UtcDateTime), CohortVideoId = videoId, LabellerVersion = Version, Source = source,
    };

    public static LabelCheckSample Sample(DateTimeOffset createdAt, DataSource source = DataSource.Fixture,
        string version = Version, DateTimeOffset? closedAt = null) => new()
    {
        CreatedAt = createdAt, Seed = 7, LabellerVersion = version, RequestedSize = 100, DrawnSize = 1, EligibleVideos = 1,
        EligibleChannels = 1, Source = source, ClosedAt = closedAt,
    };

    public static LabelCheckItem Item(LabelCheckSample sample, int position, DateTimeOffset createdAt,
        Guid? videoId = null, Guid? llmFormatId = null) => new()
    {
        SampleId = sample.Id, Position = position, CohortVideoId = videoId, CreatedAt = createdAt,
        LlmFormatDefinitionId = llmFormatId, LlmStoryType = StoryType.Explainer, Source = sample.Source,
    };
}
