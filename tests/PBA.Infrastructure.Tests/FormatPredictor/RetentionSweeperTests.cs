using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PBA.Application.Features.FormatPredictor.Retention;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using PBA.Infrastructure.Tests.Data;
using Pgvector.EntityFrameworkCore;
using Xunit;
using static PBA.Infrastructure.Tests.FormatPredictor.RetentionTestData;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Retention is what keeps PBA inside YouTube's 30-day rule. These run real DELETE statements against
// Postgres, because the cascades, the subqueries and the per-table isolation only exist there.
public class RetentionSweeperTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateContext();
        await TruncateAsync(db);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // One expired row in each slice 7 table, on a channel young enough to be kept, so each is deleted by its own
    // time and not by a cascade. The app never sets PredictedAt; the test does, to age the row.
    private static object[] ModelRows(CohortChannel channel, Guid formatId, DateTimeOffset at)
    {
        var snapshot = new ModelFeatureSnapshot
        {
            CohortChannelId = channel.Id, Model = FormatModelKind.A, AsOfAt = at, WrittenAt = at, FeaturesJson = "{}",
            Source = DataSource.Fixture,
        };
        var freeze = new FormatModelFreeze
        {
            FrozenAt = at, OutcomeSettingsJson = "{}", OutcomeSettingsHash = new string('0', 64), RangeTail = 0.005,
            AcceptedLabellerVersions = ["v1"], FormatIds = [formatId], SlotsPerFormat = 50, TestCloseBy = at.AddDays(280),
            GraceDays = 7, TrainingChannels = 600, Source = DataSource.Fixture,
        };
        var version = new FormatModelVersion
        {
            FreezeId = freeze.Id, Kind = FormatModelKind.A, Level = 10_000, FeatureSetVersion = "a-1", ModelJson = "{}",
            CreatedAt = at, Source = DataSource.Fixture,
        };
        var verdict = new FormatModelVerdict
        {
            FreezeId = freeze.Id, TestClosedAt = at, ScoredAt = at, FiguresJson = "{}", OutcomeSettingsHash = new string('0', 64),
            Source = DataSource.Fixture,
        };
        return
        [
            snapshot, freeze, version, verdict,
            new FormatPrediction
            {
                VersionId = version.Id, CohortChannelId = channel.Id, SnapshotId = snapshot.Id, Probability = 0.1,
                PredictedAt = at, Source = DataSource.Fixture,
            },
            new FormatVerdictChannel
            {
                VerdictId = verdict.Id, CohortChannelId = channel.Id, Succeeded = true, ScoredAt = at, Source = DataSource.Fixture,
            },
        ];
    }

    // An expired owner prediction and its expired score (slice 8), on a young owner channel, so each goes by its own
    // clock. The note is kept as long as its channel.
    private static object[] OwnerRows(Guid formatId, DateTimeOffset at)
    {
        var channel = Channel(formatId, Now.AddDays(-1), CohortStatus.Enrolled, source: DataSource.OwnerFixture);
        var prediction = new OwnerPrediction
        {
            CohortChannelId = channel.Id, Kind = OwnerPredictionKind.B0, Level = 10_000, Probability = 0.2, Low = 0.1, High = 0.3,
            Channels = 40, Successes = 8, Failures = 32, OutcomeSettingsJson = "{}", OutcomeSettingsHash = new string('0', 64),
            InputsJson = "{}", PredictedAt = at, Source = DataSource.OwnerFixture,
        };
        return
        [
            channel, prediction,
            new OwnerPredictionScore
            {
                OwnerPredictionId = prediction.Id, ScoredAt = at, Ending = OwnerEnding.Failure, Reached = false, Brier = 0.04,
                WorstCaseBrier = 0.04, ViewCountEpochsJson = "[]", Source = DataSource.OwnerFixture,
            },
            new OwnerChannelNote { CohortChannelId = channel.Id, WrittenAt = at, Text = "note", Source = DataSource.OwnerFixture },
        ];
    }

    private async Task SeedAsync(params object[] rows)
    {
        await using var db = fixture.CreateContext();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private async Task<RetentionRun> SweepAsync(bool approved = false, bool confirmRevoked = false,
        DateTimeOffset? at = null, ApplicationDbContext? context = null)
    {
        await using var db = context ?? fixture.CreateContext();
        return await new RetentionSweeper(db, Options(approved, confirmRevoked), new TestClock(at ?? Now),
            NullLogger<RetentionSweeper>.Instance).SweepAsync(default);
    }

    private async Task<HashSet<Guid>> IdsAsync<T>(Func<T, Guid> id) where T : class
    {
        await using var db = fixture.CreateContext();
        return (await db.Set<T>().AsNoTracking().ToListAsync()).Select(id).ToHashSet();
    }

    [Fact]
    public async Task Sweep_StatisticsUnapproved_DeletedAtLimitMinusMargin_KeptJustBefore()
    {
        var format = Format(Now.AddDays(-1));
        var (a, b) = (Channel(format.Id, Now.AddDays(-1)), Channel(format.Id, Now.AddDays(-1)));
        var (expired, kept) = (Snapshot(a, Now.AddDays(-29) - Minute), Snapshot(b, Now.AddDays(-29) + Minute));
        await SeedAsync(format, a, b, expired, kept);

        await SweepAsync();

        Assert.Equal([kept.Id], await IdsAsync<CohortChannelSnapshot>(s => s.Id));
    }

    [Fact]
    public async Task Sweep_StatisticsApproved_KeptPast30Days_WhileParentConfirmed()
    {
        var format = Format(Now.AddDays(-100));
        var channel = Channel(format.Id, Now.AddDays(-70), CohortStatus.Enrolled, lastConfirmedAt: Now.AddDays(-2));
        var snapshot = Snapshot(channel, Now.AddDays(-60));
        await SeedAsync(format, channel, snapshot);

        await SweepAsync(approved: true);

        Assert.Equal([snapshot.Id], await IdsAsync<CohortChannelSnapshot>(s => s.Id));
    }

    [Fact]
    public async Task Sweep_StatisticsApproved_DeletedWhenParentUnconfirmedFor30Days()
    {
        var format = Format(Now.AddDays(-100));
        var stale = Channel(format.Id, Now.AddDays(-70), CohortStatus.Enrolled, lastConfirmedAt: Now.AddDays(-29) - Minute);
        var never = Channel(format.Id, Now.AddDays(-70), CohortStatus.Enrolled, lastConfirmedAt: null);
        var fresh = Channel(format.Id, Now.AddDays(-70), CohortStatus.Enrolled, lastConfirmedAt: Now.AddDays(-2));
        var kept = Snapshot(fresh, Now.AddDays(-10));
        await SeedAsync(format, stale, never, fresh, Snapshot(stale, Now.AddDays(-10)), Snapshot(never, Now.AddDays(-10)), kept);

        await SweepAsync(approved: true);

        Assert.Equal([kept.Id], await IdsAsync<CohortChannelSnapshot>(s => s.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sweep_VanishedParent_ChannelSnapshotsDeleted_KeyRowAndDecisionsKept(bool approved)
    {
        var format = Format(Now.AddDays(-5));
        var vanished = Channel(format.Id, Now.AddDays(-3), CohortStatus.Vanished, lastConfirmedAt: Now.AddDays(-1));
        var decision = Decision(vanished, Now.AddDays(-1));
        await SeedAsync(format, vanished, Snapshot(vanished, Now.AddDays(-2)), Snapshot(vanished, Now.AddDays(-1)), decision);

        await SweepAsync(approved);

        Assert.Empty(await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Equal([vanished.Id], await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Equal([decision.Id], await IdsAsync<EnrolmentDecision>(d => d.Id));
    }

    [Fact]
    public async Task Sweep_MetadataNotRefreshed_Deleted_StatisticsSurvive()
    {
        var format = Format(Now.AddDays(-100));
        var channel = Channel(format.Id, Now.AddDays(-50), CohortStatus.Enrolled, lastConfirmedAt: Now.AddDays(-1));
        var snapshot = Snapshot(channel, Now.AddDays(-40));
        await SeedAsync(format, channel, Metadata(channel, Now.AddDays(-29) - Minute), snapshot);

        await SweepAsync(approved: true);

        Assert.Empty(await IdsAsync<CohortChannelMetadata>(m => m.CohortChannelId));
        Assert.Equal([snapshot.Id], await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Equal([channel.Id], await IdsAsync<CohortChannel>(c => c.Id));
    }

    [Fact]
    public async Task Sweep_DerivedPastCutoff_KeyRowDeleted_ChildrenCascade()
    {
        var format = Format(Now.AddDays(-100));
        var old = Channel(format.Id, Now.AddDays(-29) - Minute);
        var young = Channel(format.Id, Now.AddDays(-2));
        var (oldRun, youngRun) = (SearchRun(format.Id, Now.AddDays(-29) - Minute), SearchRun(format.Id, Now.AddDays(-2)));
        await SeedAsync(format, old, young, Metadata(old, Now), Snapshot(old, Now), Decision(old, Now),
            oldRun, youngRun, Hit(oldRun, Now), Hit(youngRun, Now), Decision(young, Now));

        await SweepAsync();

        Assert.Equal([young.Id], await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Empty(await IdsAsync<CohortChannelMetadata>(m => m.CohortChannelId));
        Assert.Empty(await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Equal([young.Id], (await IdsAsync<EnrolmentDecision>(d => d.CohortChannelId)));
        Assert.Equal([youngRun.Id], await IdsAsync<DiscoveryRun>(r => r.Id));
        Assert.Equal([youngRun.Id], await IdsAsync<DiscoveryHit>(h => h.DiscoveryRunId));
    }

    [Fact]
    public async Task Sweep_OwnTables_LedgerAndRunsOlderThan400Days_Deleted_FormatsKept()
    {
        var format = Format(Now.AddYears(-5));
        var (oldLedger, youngLedger) = (Ledger(Now.AddDays(-399) - Minute), Ledger(Now.AddDays(-399) + Minute));
        var (oldRun, youngRun) = (CompletedRun(Now.AddDays(-399) - Minute), CompletedRun(Now.AddDays(-2)));
        await SeedAsync(format, oldLedger, youngLedger, oldRun, youngRun);

        var current = await SweepAsync();

        Assert.Equal([format.Id], await IdsAsync<FormatDefinition>(f => f.Id));
        Assert.Equal([youngLedger.Id], await IdsAsync<QuotaLedgerEntry>(e => e.Id));
        Assert.Equal(new HashSet<Guid> { youngRun.Id, current.Id }, await IdsAsync<RetentionRun>(r => r.Id));
    }

    [Fact]
    public Task Sweep_FixtureRows_FollowSameClocks() => AssertSameClocksFor(DataSource.Fixture);

    [Fact]
    public Task Sweep_UnknownSource_TreatedAsLive() => AssertSameClocksFor(DataSource.Unknown);

    private async Task AssertSameClocksFor(DataSource source)
    {
        var format = Format(Now.AddDays(-100));
        var old = Channel(format.Id, Now.AddDays(-29) - Minute, source: source);
        var young = Channel(format.Id, Now.AddDays(-1), source: source);
        var (expired, kept) = (Snapshot(young, Now.AddDays(-29) - Minute), Snapshot(young, Now.AddDays(-1)));
        await SeedAsync(format, old, young, expired, kept);

        await SweepAsync();

        Assert.Equal([young.Id], await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Equal([kept.Id], await IdsAsync<CohortChannelSnapshot>(s => s.Id));
    }

    [Fact]
    public async Task Sweep_OneTableFails_OthersSwept_FailedTablesRecorded()
    {
        var format = Format(Now.AddDays(-100));
        var young = Channel(format.Id, Now.AddDays(-1));
        var old = Channel(format.Id, Now.AddDays(-40));
        await SeedAsync(format, young, old, Metadata(young, Now.AddDays(-40)), Snapshot(young, Now.AddDays(-40)), Ledger(Now.AddDays(-500)));
        var interceptor = new FailingDeleteInterceptor("CohortChannelMetadata");
        var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(fixture.DataSource, o => o.UseVector()).AddInterceptors(interceptor).Options);

        var run = await SweepAsync(context: context);

        Assert.Equal(1, interceptor.Fired);
        Assert.Equal([young.Id], await IdsAsync<CohortChannelMetadata>(m => m.CohortChannelId));
        Assert.Empty(await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Equal([young.Id], await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Empty(await IdsAsync<QuotaLedgerEntry>(e => e.Id));
        Assert.Equal(["CohortChannelMetadata"], run.FailedTables);
        Assert.NotNull(run.CompletedAt);
        Assert.Equal(1, run.DeletedByTable["CohortChannels"]);
        Assert.Equal(1, run.DeletedByTable["CohortChannelSnapshots"]);
    }

    [Fact]
    public async Task Sweep_RecordsDeletedCountsPerTable()
    {
        var expired = Now.AddDays(-40);
        var format = Format(Now.AddDays(-100));
        var young = Channel(format.Id, Now.AddDays(-1));
        var youngRun = SearchRun(format.Id, Now.AddDays(-1));
        var kept = Video(young, Now.AddDays(-1), lastConfirmedAt: Now);
        var tracked = Channel(format.Id, Now.AddDays(-1));
        var oldSample = LabellingTestData.Sample(expired, closedAt: expired);
        var oldPass = new CollectorPassRun { QuotaDay = new DateOnly(2025, 1, 1), Attempt = 1, StartedAt = Now.AddDays(-450) };
        await SeedAsync(format, young, youngRun, oldPass,
            new CollectorStepRun { CollectorPassRunId = oldPass.Id, Step = "Tracking", Ending = "Finished", EndedAt = Now.AddDays(-450) },
            new CollectorRetentionRefusal { QuotaDay = new DateOnly(2025, 1, 2), FirstAt = Now.AddDays(-450), LastAt = Now.AddDays(-450), LastReason = "stale" },
            Snapshot(young, expired), Snapshot(young, expired.AddDays(-1)), Metadata(young, expired),
            Hit(youngRun, expired), Hit(youngRun, expired), Hit(youngRun, expired), SearchRun(format.Id, expired),
            Decision(young, expired), Decision(young, expired), Channel(format.Id, expired),
            Ledger(Now.AddDays(-500)), Ledger(Now.AddDays(-450)), CompletedRun(Now.AddDays(-450)),
            kept, VideoSnapshot(kept, expired), VideoMetadata(kept, expired), VideoFlags(kept, expired),
            VideoText(kept, expired), Outcome(kept, 7, expired), Video(young, expired), tracked, Tracking(tracked, expired),
            LabellingTestData.Label(kept, expired, format.Id), oldSample, LabellingTestData.Item(oldSample, 1, expired, kept.Id),
            LabellingTestData.Call(Now.AddDays(-450), kept.Id));
        await SeedAsync([.. ModelRows(tracked, format.Id, expired)]);
        await SeedAsync([.. OwnerRows(format.Id, expired)]);

        var run = await SweepAsync();

        Assert.Equal(new Dictionary<string, int>
        {
            ["CohortChannelSnapshots"] = 2, ["CohortChannelMetadata"] = 1, ["DiscoveryHits"] = 3, ["DiscoveryRuns"] = 1,
            ["EnrolmentDecisions"] = 2, ["CohortChannels"] = 1, ["QuotaLedgerEntries"] = 2, ["RetentionRuns"] = 1,
            ["CohortVideoSnapshots"] = 1, ["CohortVideoMetadata"] = 1, ["CohortVideoFlags"] = 1, ["CohortVideoText"] = 1,
            ["CohortVideoOutcomes"] = 1, ["CohortVideos"] = 1, ["CohortChannelTracking"] = 1,
            ["VideoLabels"] = 1, ["LabelCheckSamples"] = 1, ["LabelCheckItems"] = 1, ["LabellingCalls"] = 1,
            ["CollectorStepRuns"] = 1, ["CollectorPassRuns"] = 1, ["CollectorRetentionRefusals"] = 1,
            ["FormatVerdictChannels"] = 1, ["FormatPredictions"] = 1, ["FormatModelVerdicts"] = 1, ["FormatModelVersions"] = 1,
            ["FormatModelFreezes"] = 1, ["ModelFeatureSnapshots"] = 1, ["OwnerPredictionScores"] = 1, ["OwnerPredictions"] = 1,
        }, run.DeletedByTable);
        await using var db = fixture.CreateContext();
        var expectedKeys = RetentionRegistry.Rules.Where(r => !r.Value.KeptIndefinitely)
            .Select(r => db.Model.FindEntityType(r.Key)!.GetTableName()!);
        Assert.Equal(expectedKeys.Order(StringComparer.Ordinal), run.DeletedByTable.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(run.FailedTables);
        Assert.False(run.ApprovalDependentDeletesSkipped);
    }

    // Approval-age rows (60 days old) that only approval would keep, plus rows that expire either way.
    private async Task<(CohortChannel Kept, CohortChannelSnapshot OldStats, DiscoveryRun OldRun)> SeedGuardScenarioAsync(
        RetentionRun previous)
    {
        var format = Format(Now.AddDays(-100));
        var channel = Channel(format.Id, Now.AddDays(-60), CohortStatus.Enrolled, lastConfirmedAt: Now.AddDays(-2));
        var vanished = Channel(format.Id, Now.AddDays(-2), CohortStatus.Vanished);
        var oldStats = Snapshot(channel, Now.AddDays(-60));
        var oldRun = SearchRun(format.Id, Now.AddDays(-60));
        await SeedAsync(format, channel, vanished, oldStats, oldRun, Decision(channel, Now.AddDays(-60)),
            Metadata(channel, Now.AddDays(-40)), Snapshot(vanished, Now.AddDays(-1)), previous);
        return (channel, oldStats, oldRun);
    }

    [Fact]
    public async Task Sweep_ApprovalDropped_SkipsApprovalDependentDeletes_UntilRevocationConfirmed()
    {
        var (channel, oldStats, oldRun) = await SeedGuardScenarioAsync(CompletedRun(Now.AddHours(-1), approvedAtRun: true));

        var run = await SweepAsync(approved: false);

        Assert.Contains(channel.Id, await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Equal([oldStats.Id], await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Equal([oldRun.Id], await IdsAsync<DiscoveryRun>(r => r.Id));
        Assert.Single(await IdsAsync<EnrolmentDecision>(d => d.Id));
        Assert.Empty(await IdsAsync<CohortChannelMetadata>(m => m.CohortChannelId));
        Assert.False(run.ApprovedAtRun);
        Assert.True(run.ApprovalDependentDeletesSkipped);
        Assert.NotNull(run.CompletedAt);
    }

    [Fact]
    public async Task Sweep_ApprovalDropped_GuardPersistsAcrossRuns()
    {
        var (_, oldStats, oldRun) = await SeedGuardScenarioAsync(CompletedRun(Now.AddHours(-1), approvedAtRun: true));
        await SweepAsync(approved: false);

        var second = await SweepAsync(approved: false, at: Now.AddHours(1));

        Assert.True(second.ApprovalDependentDeletesSkipped);
        Assert.Equal([oldStats.Id], await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Equal([oldRun.Id], await IdsAsync<DiscoveryRun>(r => r.Id));
    }

    [Fact]
    public async Task Sweep_ApprovalRevocationConfirmed_DeletesNormally()
    {
        var (channel, _, _) = await SeedGuardScenarioAsync(CompletedRun(Now.AddHours(-1), approvedAtRun: true));

        var run = await SweepAsync(approved: false, confirmRevoked: true);
        var after = await SweepAsync(approved: false, confirmRevoked: false, at: Now.AddHours(1));

        Assert.False(run.ApprovalDependentDeletesSkipped);
        Assert.DoesNotContain(channel.Id, await IdsAsync<CohortChannel>(c => c.Id));
        Assert.Empty(await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Empty(await IdsAsync<DiscoveryRun>(r => r.Id));
        Assert.False(after.ApprovalDependentDeletesSkipped);
    }

    [Fact]
    public async Task Sweep_IncompleteRun_IgnoredByGuard()
    {
        var (_, _, oldRun) = await SeedGuardScenarioAsync(CompletedRun(Now.AddHours(-2)));
        await SeedAsync(new RetentionRun { StartedAt = Now.AddMinutes(-10), ApprovedAtRun = true });

        var run = await SweepAsync(approved: false);

        Assert.False(run.ApprovalDependentDeletesSkipped);
        Assert.DoesNotContain(oldRun.Id, await IdsAsync<DiscoveryRun>(r => r.Id));
    }

    // The guard holds history at the approved limits; it must never hold it forever. Unconfirmed channels'
    // statistics and rows past the 36-month cap still go while the guard is on.
    [Fact]
    public async Task Sweep_GuardActive_StillAppliesApprovedLimits()
    {
        var (kept, keptStats, keptRun) = await SeedGuardScenarioAsync(CompletedRun(Now.AddHours(-1), approvedAtRun: true));
        var format = Format(Now.AddDays(-2000));
        var unconfirmed = Channel(format.Id, Now.AddDays(-60), CohortStatus.Enrolled, lastConfirmedAt: Now.AddDays(-40));
        var unconfirmedStats = Snapshot(unconfirmed, Now.AddDays(-5));
        var ancient = Channel(format.Id, Now.AddMonths(-37), CohortStatus.Enrolled, lastConfirmedAt: Now.AddDays(-1));
        var ancientRun = SearchRun(format.Id, Now.AddMonths(-37));
        await SeedAsync(format, unconfirmed, unconfirmedStats, ancient, ancientRun);

        var run = await SweepAsync(approved: false);

        Assert.True(run.ApprovalDependentDeletesSkipped);
        Assert.Equal([keptStats.Id], await IdsAsync<CohortChannelSnapshot>(s => s.Id));
        Assert.Equal([keptRun.Id], await IdsAsync<DiscoveryRun>(r => r.Id));
        var channels = await IdsAsync<CohortChannel>(c => c.Id);
        Assert.Contains(kept.Id, channels);
        Assert.DoesNotContain(ancient.Id, channels);
    }
}
