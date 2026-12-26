using Microsoft.EntityFrameworkCore;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>Builds Format Predictor rows at exact ages for the retention tests. Instants are UTC, because
/// Npgsql rejects other offsets, and fixture channel ids carry the prefix the check constraint demands.</summary>
internal static class RetentionTestData
{
    public static Task TruncateAsync(ApplicationDbContext db) => db.Database.ExecuteSqlRawAsync(
        """
        TRUNCATE "OwnerPredictionScores", "OwnerPredictions", "OwnerChannelNotes", "FormatVerdictChannels", "FormatPredictions", "FormatModelVerdicts", "FormatModelVersions",
                 "FormatModelFreezes", "ModelFeatureSnapshots", "LabelCheckItems", "LabelCheckSamples", "VideoLabels", "LabellingCalls", "LabellerVersionRecords",
                 "CohortVideoOutcomes", "CohortVideoSnapshots", "CohortVideoText", "CohortVideoFlags",
                 "CohortVideoMetadata", "CohortVideos", "CohortChannelTracking",
                 "DiscoveryHits", "DiscoveryRuns", "EnrolmentDecisions", "CohortChannelMetadata",
                 "CohortChannelSnapshots", "CohortChannels", "FormatDefinitions",
                 "QuotaLedgerEntries", "RetentionRuns", "CollectorStepRuns", "CollectorPassRuns",
                 "CollectorRetentionRefusals" CASCADE
        """);

    public static TestOptionsMonitor<FormatPredictorOptions> Options(bool approved = false, bool confirmRevoked = false,
        FormatPredictorRetentionOptions? retention = null) =>
        new(new FormatPredictorOptions
        {
            DerivedMetricsApproved = approved,
            ApprovalReference = approved ? "2027-03-01 ticket 12345" : null,
            ConfirmApprovalRevoked = confirmRevoked,
            Retention = retention ?? new(),
        });

    public static FormatDefinition Format(DateTimeOffset createdAt) => new()
    {
        Key = $"fmt-{Guid.NewGuid():N}", Name = "Format", Description = "Test format", IsActive = true, CreatedAt = createdAt,
    };

    public static CohortChannel Channel(Guid formatId, DateTimeOffset firstFoundAt, CohortStatus status = CohortStatus.Candidate,
        DateTimeOffset? lastConfirmedAt = null, DataSource source = DataSource.Fixture) => new()
    {
        ChannelId = $"{(source.IsFixture() ? "FIXTURE_" : "")}UC{Guid.NewGuid():N}",
        StratumFormatId = formatId, FirstFoundAt = firstFoundAt, Status = status,
        LastConfirmedAt = lastConfirmedAt, Source = source,
    };

    public static CohortChannelSnapshot Snapshot(CohortChannel channel, DateTimeOffset capturedAt) => new()
    {
        CohortChannelId = channel.Id, CapturedOn = DateOnly.FromDateTime(capturedAt.UtcDateTime),
        CapturedAt = capturedAt, Subscribers = 100, VideoCount = 4, Source = channel.Source,
    };

    public static CohortChannelMetadata Metadata(CohortChannel channel, DateTimeOffset refreshedAt) => new()
    {
        CohortChannelId = channel.Id, UploadsPlaylistId = "FIXTURE_UU1", AccountCreatedAt = refreshedAt.AddDays(-100),
        RefreshedAt = refreshedAt, Source = channel.Source,
    };

    public static EnrolmentDecision Decision(CohortChannel channel, DateTimeOffset decidedAt) => new()
    {
        CohortChannelId = channel.Id, DecidedAt = decidedAt, Outcome = EnrolmentOutcome.Rejected,
        RulesVersion = "test", Source = channel.Source,
    };

    public static DiscoveryRun SearchRun(Guid formatId, DateTimeOffset ranAt, DataSource source = DataSource.Fixture) => new()
    {
        FormatDefinitionId = formatId, Query = "q", PublishedAfter = ranAt.AddDays(-7), RanAt = ranAt, ResultCount = 1, Source = source,
    };

    public static DiscoveryHit Hit(DiscoveryRun run, DateTimeOffset foundAt) => new()
    {
        DiscoveryRunId = run.Id, Rank = 1, VideoId = "FIXTURE_v1", ChannelId = $"FIXTURE_UC{Guid.NewGuid():N}",
        FoundAt = foundAt, Source = run.Source,
    };

    public static CohortVideo Video(CohortChannel channel, DateTimeOffset firstSeenAt,
        VideoTrackingStatus status = VideoTrackingStatus.Tracking, DateTimeOffset? lastConfirmedAt = null) => new()
    {
        VideoId = $"{(channel.Source == DataSource.Fixture ? "FIXTURE_" : "")}v{Guid.NewGuid():N}",
        CohortChannelId = channel.Id, FirstSeenAt = firstSeenAt, SettleBy = firstSeenAt.AddDays(16),
        EarlySettleBy = firstSeenAt.AddDays(9), Status = status, LastConfirmedAt = lastConfirmedAt, Source = channel.Source,
    };

    public static CohortVideoMetadata VideoMetadata(CohortVideo video, DateTimeOffset refreshedAt) => new()
    {
        CohortVideoId = video.Id, PublishedAt = video.FirstSeenAt.AddHours(-1), DurationSeconds = 120,
        RefreshedAt = refreshedAt, Source = video.Source,
    };

    public static CohortVideoFlags VideoFlags(CohortVideo video, DateTimeOffset refreshedAt) => new()
    {
        CohortVideoId = video.Id, MadeForKids = false, CategoryId = "22", RefreshedAt = refreshedAt, Source = video.Source,
    };

    public static CohortVideoText VideoText(CohortVideo video, DateTimeOffset refreshedAt) => new()
    {
        CohortVideoId = video.Id, Title = "Fixture title", RefreshedAt = refreshedAt, Source = video.Source,
    };

    public static CohortVideoSnapshot VideoSnapshot(CohortVideo video, DateTimeOffset capturedAt) => new()
    {
        CohortVideoId = video.Id, CapturedOn = DateOnly.FromDateTime(capturedAt.UtcDateTime), CapturedAt = capturedAt,
        Views = 1000, Likes = 10, Comments = 1, Source = video.Source,
    };

    // A Missing reading has no age and no level flags, as CK_CohortVideoOutcomes_MissingHasNoReading demands.
    public static CohortVideoOutcome Outcome(CohortVideo video, int day, DateTimeOffset settledAt,
        ReadingStatus status = ReadingStatus.OnTime)
    {
        var read = status != ReadingStatus.Missing;
        return new CohortVideoOutcome
        {
            CohortVideoId = video.Id, Day = day, SettledAt = settledAt, DueAt = settledAt, Status = status,
            AgeHours = read ? day * 24.0 : null, Level1 = 1_000, Level2 = 10_000, Level3 = 100_000,
            ReachedLevel1 = read ? true : null, ReachedLevel2 = read ? false : null, ReachedLevel3 = read ? false : null,
            Source = video.Source,
        };
    }

    public static CohortChannelTracking Tracking(CohortChannel channel, DateTimeOffset startedAt) => new()
    {
        CohortChannelId = channel.Id, StartedAt = startedAt, Source = channel.Source,
    };

    /// <summary>One metadata, flags, text, snapshot and day-7 outcome row for the video, all at the same instant.</summary>
    public static object[] Tree(CohortVideo video, DateTimeOffset at) =>
    [
        VideoMetadata(video, at), VideoFlags(video, at), VideoText(video, at), VideoSnapshot(video, at), Outcome(video, 7, at),
    ];

    public static QuotaLedgerEntry Ledger(DateTimeOffset at) => new()
    {
        QuotaDay = DateOnly.FromDateTime(at.UtcDateTime), Bucket = QuotaBucket.Shared, Method = "channels.list",
        Units = 1, Source = DataSource.Fixture, Outcome = QuotaCallOutcome.Succeeded, At = at,
    };

    public static RetentionRun CompletedRun(DateTimeOffset at, bool approvedAtRun = false, bool skipped = false) => new()
    {
        StartedAt = at, CompletedAt = at, ApprovedAtRun = approvedAtRun, ApprovalDependentDeletesSkipped = skipped,
    };
}
