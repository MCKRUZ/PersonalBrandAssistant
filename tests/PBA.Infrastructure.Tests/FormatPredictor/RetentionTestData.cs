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
        TRUNCATE "DiscoveryHits", "DiscoveryRuns", "EnrolmentDecisions", "CohortChannelMetadata",
                 "CohortChannelSnapshots", "CohortChannels", "FormatDefinitions",
                 "QuotaLedgerEntries", "RetentionRuns" CASCADE
        """);

    public static TestOptionsMonitor<FormatPredictorOptions> Options(bool approved = false, bool confirmRevoked = false) =>
        new(new FormatPredictorOptions
        {
            DerivedMetricsApproved = approved,
            ApprovalReference = approved ? "2027-03-01 ticket 12345" : null,
            ConfirmApprovalRevoked = confirmRevoked,
        });

    public static FormatDefinition Format(DateTimeOffset createdAt) => new()
    {
        Key = $"fmt-{Guid.NewGuid():N}", Name = "Format", Description = "Test format", IsActive = true, CreatedAt = createdAt,
    };

    public static CohortChannel Channel(Guid formatId, DateTimeOffset firstFoundAt, CohortStatus status = CohortStatus.Candidate,
        DateTimeOffset? lastConfirmedAt = null, DataSource source = DataSource.Fixture) => new()
    {
        ChannelId = $"{(source == DataSource.Fixture ? "FIXTURE_" : "")}UC{Guid.NewGuid():N}",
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
        CohortChannelId = channel.Id, DecidedAt = decidedAt, Outcome = EnrolmentOutcome.Deferred,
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
