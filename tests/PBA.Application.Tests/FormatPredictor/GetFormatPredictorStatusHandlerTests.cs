using Microsoft.EntityFrameworkCore;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Retention;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Application.Tests.FormatPredictor;

// The owner reviews slice 2 against this report. If it disagreed with the quota guard or with enrolment's
// labels, the review would be against wrong numbers, so it is checked against both conventions here.
public class GetFormatPredictorStatusHandlerTests
{
    internal static readonly DateOnly Today = new(2026, 7, 1);
    internal static readonly DateTimeOffset Now = new(2026, 7, 1, 19, 0, 0, TimeSpan.Zero);
    internal static readonly DateTimeOffset TodayStartedAt = new(2026, 7, 1, 7, 0, 0, TimeSpan.Zero); // Pacific midnight

    internal static ApplicationDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    internal static FormatPredictorSettingsView Settings(bool enabled = true, FormatPredictorSource source = FormatPredictorSource.Fixture,
        bool approved = false, bool hasReference = false, bool confirmRevoked = false, LabellingSettingsView? labelling = null) =>
        new(enabled, approved, hasReference, confirmRevoked, source, Today, 4000, 90, 5000, 50,
            Now, TodayStartedAt, new FormatPredictorTrackingOptions().ToThresholds(), labelling ?? Labelling(),
            new FormatPredictorResultsOptions().ToView(new FormatPredictorRetentionOptions()),
            new LiveWeekSettingsView(RecentDays(), 10000, 100, 10000), new FormatPredictorModelsOptions().ToView());

    // The seven quota days ending today. July is UTC-7, so each Pacific day starts at 07:00 UTC.
    internal static IReadOnlyList<QuotaDayWindow> RecentDays() =>
    [
        .. Enumerable.Range(0, 7).Reverse().Select(back => Today.AddDays(-back)).Select(d => new QuotaDayWindow(d,
            new DateTimeOffset(d.ToDateTime(new TimeOnly(7, 0)), TimeSpan.Zero),
            new DateTimeOffset(d.AddDays(1).ToDateTime(new TimeOnly(7, 0)), TimeSpan.Zero))),
    ];

    internal static LabellingSettingsView Labelling(bool enabled = true, string version = "v1", int checkSize = 100) =>
        new(enabled, version, 2000, checkSize, 29);

    internal static RetentionHealthVerdict Healthy(RetentionRun? run = null) =>
        new(true, null, run ?? new RetentionRun { StartedAt = Now.AddHours(-1), CompletedAt = Now.AddHours(-1) });

    internal static FormatDefinition Format(string key, bool active = true) =>
        new() { Key = key, Name = key.ToUpperInvariant(), Description = key, IsActive = active, CreatedAt = Now };

    private static int _channelNumber;

    internal static CohortChannel Channel(Guid stratum, CohortStatus status, DataSource source = DataSource.Fixture) => new()
    {
        ChannelId = (source == DataSource.Fixture ? "FIXTURE_UC" : "UC") + Interlocked.Increment(ref _channelNumber),
        StratumFormatId = stratum, Status = status, FirstFoundAt = Now.AddDays(-3), Source = source,
        EnrolledAt = status == CohortStatus.Enrolled ? Now.AddDays(-2) : null,
    };

    /// <summary>Rules before the first failed one passed, the failed ones failed, the rest were not evaluated.</summary>
    private static EnrolmentDecision Decision(Guid channelId, EnrolmentOutcome outcome, DateTimeOffset at, params EnrolmentRule[] failed)
    {
        var firstFailed = failed.Length == 0
            ? -1
            : failed.Min(r => EnrolmentRules.EvaluationOrder.ToList().IndexOf(r));
        var reasons = EnrolmentRules.EvaluationOrder.Select((rule, i) => new EnrolmentReasonResult(rule,
            failed.Contains(rule) ? RuleResult.Failed
            : firstFailed >= 0 && i < firstFailed ? RuleResult.Passed
            : RuleResult.NotEvaluated));
        return new EnrolmentDecision
        {
            CohortChannelId = channelId, Outcome = outcome, DecidedAt = at, Reasons = [.. reasons],
            RulesVersion = "test", Source = DataSource.Fixture,
        };
    }

    internal static QuotaLedgerEntry Ledger(QuotaBucket bucket, int units, QuotaCallOutcome outcome, DateOnly day,
        DataSource source = DataSource.Fixture) =>
        new() { QuotaDay = day, Bucket = bucket, Method = "test", Units = units, Source = source, Outcome = outcome, At = Now };

    internal static async Task<FormatPredictorStatusDto> RunAsync(ApplicationDbContext db, FormatPredictorSettingsView s, RetentionHealthVerdict v)
    {
        var settings = new Mock<IFormatPredictorSettingsReader>();
        settings.Setup(r => r.Read()).Returns(s);
        var health = new Mock<IRetentionHealth>();
        health.Setup(h => h.CheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(v);
        var result = await new GetFormatPredictorStatus.Handler(db, settings.Object, health.Object)
            .Handle(new GetFormatPredictorStatus.Query(), CancellationToken.None);
        Assert.True(result.IsSuccess);
        return result.Value!;
    }

    private static void AddRejected(ApplicationDbContext db, Guid stratum, params EnrolmentRule[] failed)
    {
        var channel = Channel(stratum, CohortStatus.Rejected);
        db.CohortChannels.Add(channel);
        db.EnrolmentDecisions.Add(Decision(channel.Id, EnrolmentOutcome.Rejected, Now, failed));
    }

    [Fact]
    public async Task Status_CountsByRule_QuotaPerBucket_RetentionHealth()
    {
        await using var db = CreateContext();
        var (a, b, c) = (Format("a"), Format("b"), Format("c", active: false));
        db.FormatDefinitions.AddRange(a, b, c);
        db.CohortChannels.AddRange(
            Channel(a.Id, CohortStatus.Candidate), Channel(a.Id, CohortStatus.Candidate),
            Channel(a.Id, CohortStatus.Enrolled), Channel(a.Id, CohortStatus.Enrolled), Channel(a.Id, CohortStatus.Enrolled));
        var vanished = Channel(a.Id, CohortStatus.Vanished);
        db.CohortChannels.Add(vanished);
        db.EnrolmentDecisions.Add(Decision(vanished.Id, EnrolmentOutcome.Vanished, Now));
        AddRejected(db, a.Id, EnrolmentRule.Subscribers);
        AddRejected(db, a.Id, EnrolmentRule.SubscribersVisible);
        AddRejected(db, a.Id, EnrolmentRule.UploadHistoryAffordable);
        AddRejected(db, a.Id, EnrolmentRule.StratumCapacity);
        AddRejected(db, a.Id, EnrolmentRule.Age);
        AddRejected(db, a.Id);
        var agedOut = Channel(a.Id, CohortStatus.Rejected);
        db.CohortChannels.Add(agedOut);
        db.EnrolmentDecisions.AddRange(
            Decision(agedOut.Id, EnrolmentOutcome.Rejected, Now.AddDays(-14)),
            Decision(agedOut.Id, EnrolmentOutcome.Rejected, Now, EnrolmentRule.Age));
        db.QuotaLedgerEntries.AddRange(
            Ledger(QuotaBucket.Shared, 1, QuotaCallOutcome.Reserved, Today),
            Ledger(QuotaBucket.Shared, 2, QuotaCallOutcome.Succeeded, Today),
            Ledger(QuotaBucket.Shared, 1, QuotaCallOutcome.Failed, Today),
            Ledger(QuotaBucket.Search, 1, QuotaCallOutcome.Succeeded, Today),
            Ledger(QuotaBucket.Search, 1, QuotaCallOutcome.QuotaExceeded, Today),
            Ledger(QuotaBucket.Shared, 50, QuotaCallOutcome.Succeeded, Today.AddDays(-1)));
        await db.SaveChangesAsync();
        var run = new RetentionRun
        {
            StartedAt = Now.AddHours(-1), CompletedAt = Now.AddHours(-1),
            DeletedByTable = new Dictionary<string, int> { ["CohortChannels"] = 3 },
        };

        var status = await RunAsync(db, Settings(), Healthy(run));

        Assert.Equal(["a", "b"], status.Strata.Select(x => x.FormatKey));
        var sa = status.Strata[0];
        Assert.Equal((2, 3, 1), (sa.Candidates, sa.Enrolled, sa.Vanished));
        Assert.Equal(new RejectedByRuleDto(1, 1, 1, 1, 2, 1, 0), sa.RejectedByRule);
        Assert.Equal(7, sa.RejectedTotal);
        Assert.Equal(new StratumCountsDto(b.Id, "b", "B", true, 50, 0, 0, 0, 0, 0, new RejectedByRuleDto(0, 0, 0, 0, 0, 0, 0)),
            status.Strata[1]);
        Assert.All(status.Strata, x => Assert.Equal(50, x.Target));

        Assert.Equal(Today, status.Quota.QuotaDay);
        Assert.Equal(
            [
                new QuotaBucketStatusDto(QuotaBucket.Shared, 4, 4000, 3996, false),
                new QuotaBucketStatusDto(QuotaBucket.Search, 2, 90, 88, true),
                new QuotaBucketStatusDto(QuotaBucket.BatchGetStats, 0, 5000, 5000, false),
            ],
            status.Quota.Buckets);

        Assert.True(status.Retention.IsHealthy);
        Assert.Equal(3, status.Retention.DeletedByTable["CohortChannels"]);
        Assert.Equal(GetFormatPredictorStatus.CountsLabel, status.CountsLabel);
        Assert.Empty(status.Warnings);
        Assert.Equal(6, await db.QuotaLedgerEntries.CountAsync());
    }

    [Fact]
    public async Task Handle_EnrolledThenVanished_CountsEnrolledNotVanished()
    {
        await using var db = CreateContext();
        var format = Format("a");
        db.FormatDefinitions.Add(format);
        var enrolledThenVanished = Channel(format.Id, CohortStatus.Vanished);
        enrolledThenVanished.EnrolledAt = Now.AddDays(-2);
        db.CohortChannels.AddRange(
            Channel(format.Id, CohortStatus.Enrolled), enrolledThenVanished, Channel(format.Id, CohortStatus.Vanished));
        await db.SaveChangesAsync();

        var status = await RunAsync(db, Settings(), Healthy());

        var s = Assert.Single(status.Strata);
        Assert.Equal((2, 1), (s.Enrolled, s.Vanished));
    }

    // A channel that enrolled and later vanished is still part of the sample's history; the owner needs to see
    // how many there are without them hiding inside Enrolled or inflating the never-enrolled Vanished count.
    [Fact]
    public async Task Handle_EnrolledThenVanished_CountedInOwnField()
    {
        await using var db = CreateContext();
        var format = Format("a");
        db.FormatDefinitions.Add(format);
        var enrolledThenVanished = Channel(format.Id, CohortStatus.Vanished);
        enrolledThenVanished.EnrolledAt = Now.AddDays(-2);
        db.CohortChannels.AddRange(Channel(format.Id, CohortStatus.Enrolled), Channel(format.Id, CohortStatus.Enrolled),
            enrolledThenVanished, Channel(format.Id, CohortStatus.Vanished));
        await db.SaveChangesAsync();

        var status = await RunAsync(db, Settings(), Healthy());

        var s = Assert.Single(status.Strata);
        Assert.Equal((3, 1, 1), (s.Enrolled, s.Vanished, s.EnrolledThenVanished));
    }

    // Tracking's day-14 readings spend this bucket; the report must show it like the others, against its own ceiling.
    [Fact]
    public async Task Handle_QuotaReportsBatchGetStatsBucket()
    {
        await using var db = CreateContext();
        db.QuotaLedgerEntries.Add(Ledger(QuotaBucket.BatchGetStats, 3, QuotaCallOutcome.Succeeded, Today));
        await db.SaveChangesAsync();

        var status = await RunAsync(db, Settings(), Healthy());

        Assert.Equal(new QuotaBucketStatusDto(QuotaBucket.BatchGetStats, 3, 5000, 4997, false),
            status.Quota.Buckets.Single(b => b.Bucket == QuotaBucket.BatchGetStats));
    }

    [Fact]
    public async Task Status_FiltersByActiveSource()
    {
        await using var db = CreateContext();
        var format = Format("a");
        db.FormatDefinitions.Add(format);
        db.CohortChannels.AddRange(
            Channel(format.Id, CohortStatus.Enrolled), Channel(format.Id, CohortStatus.Enrolled),
            Channel(format.Id, CohortStatus.Enrolled, DataSource.YouTubeApi),
            Channel(format.Id, CohortStatus.Candidate, DataSource.YouTubeApi),
            Channel(format.Id, CohortStatus.Candidate, DataSource.YouTubeApi),
            Channel(format.Id, CohortStatus.Candidate, DataSource.YouTubeApi));
        AddRejected(db, format.Id, EnrolmentRule.Age);
        db.QuotaLedgerEntries.AddRange(
            Ledger(QuotaBucket.Shared, 5, QuotaCallOutcome.Succeeded, Today),
            Ledger(QuotaBucket.Shared, 7, QuotaCallOutcome.Succeeded, Today, DataSource.YouTubeApi));
        await db.SaveChangesAsync();

        var fixture = await RunAsync(db, Settings(), Healthy());
        var live = await RunAsync(db, Settings(source: FormatPredictorSource.YouTubeApi), Healthy());

        var f = Assert.Single(fixture.Strata);
        Assert.Equal((2, 1, 0, 1), (f.Enrolled, f.RejectedByRule.TooOld, f.Candidates, f.RejectedTotal));
        Assert.Equal(5, fixture.Quota.Buckets[0].Used);
        Assert.Equal(FormatPredictorSource.Fixture, fixture.Flags.ActiveSource);

        var l = Assert.Single(live.Strata);
        Assert.Equal((1, 3, 0), (l.Enrolled, l.Candidates, l.RejectedTotal));
        Assert.Equal(7, live.Quota.Buckets[0].Used);
        Assert.Equal(FormatPredictorSource.YouTubeApi, live.Flags.ActiveSource);
    }

    [Fact]
    public async Task Status_ShowsSkippedApprovalDependentDeletes()
    {
        await using var db = CreateContext();
        var run = new RetentionRun
        {
            StartedAt = Now.AddHours(-1), CompletedAt = Now.AddHours(-1),
            ApprovedAtRun = false, ApprovalDependentDeletesSkipped = true,
        };

        var status = await RunAsync(db, Settings(approved: false, confirmRevoked: false), Healthy(run));

        Assert.True(status.Retention.IsHealthy);
        Assert.True(status.Retention.ApprovalDependentDeletesSkipped);
        Assert.Contains(status.Warnings, w => w.Contains("FormatPredictor:ConfirmApprovalRevoked", StringComparison.Ordinal));
        Assert.True(status.Collector.WouldRunNow);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Status_CollectorVerdict_ReflectsEnabledAndRetentionHealth(bool enabled, bool healthy)
    {
        await using var db = CreateContext();
        const string reason = "no completed retention run";
        var verdict = healthy ? Healthy() : new RetentionHealthVerdict(false, reason, null);

        var status = await RunAsync(db, Settings(enabled: enabled), verdict);

        Assert.Equal(enabled && healthy, status.Collector.WouldRunNow);
        Assert.Equal(enabled ? 0 : 1, status.Collector.BlockedBy.Count(b => b.StartsWith("Disabled", StringComparison.Ordinal)));
        var retentionBlocks = status.Collector.BlockedBy
            .Where(b => b.StartsWith(PublicChannelErrorCodes.RetentionUnhealthy, StringComparison.Ordinal)).ToList();
        Assert.Equal(healthy ? 0 : 1, retentionBlocks.Count);
        Assert.Equal((enabled ? 0 : 1) + (healthy ? 0 : 1), status.Collector.BlockedBy.Count);
        if (!healthy)
        {
            Assert.Contains(reason, retentionBlocks[0], StringComparison.Ordinal);
            Assert.Contains(status.Warnings, w => w.Contains(reason, StringComparison.Ordinal));
            Assert.Equal((null, null, null), (status.Retention.LastRunStartedAt, status.Retention.LastRunCompletedAt, status.Retention.ApprovedAtRun));
            Assert.Empty(status.Retention.FailedTables);
            Assert.Empty(status.Retention.DeletedByTable);
        }
    }
}
