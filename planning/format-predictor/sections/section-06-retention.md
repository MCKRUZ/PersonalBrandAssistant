# Section 06: Retention (policy, registry, sweeper, hosted service, health)

## What this section delivers

This section builds the job that deletes Format Predictor data on schedule. It also builds the health signal that stops collection when that job isn't working.

- **`RetentionPolicy`** (pure, Application layer): it turns a retention class, the approval state and the configured limits into a "delete rows older than this" instant. It returns null when a row is kept.
- **`RetentionRegistry`** (Application layer): it maps **every** FormatPredictor entity to its retention class and its non-nullable clock property.
- **`RetentionSweeper`** (Infrastructure): it deletes whole rows with `ExecuteDeleteAsync`, one statement per table, with each table isolated so one failure doesn't stop the others. It records a `RetentionRun` as audit evidence, and it applies the **downgrade guard** so a dropped config value can't mass-delete history.
- **`FormatPredictorRetentionService`** (hosted service): it runs one pass at startup and then one every hour, **regardless of `Enabled`**.
- **`RetentionHealth`**: the "can't delete, don't collect" verdict. The slice 2 collector (section 08) checks it before every run, and the status endpoint (section 10) shows it.
- **The coverage test.** Every entity in the FormatPredictor namespace must have a retention rule whose clock is non-nullable.

This is the last section of slice 1. **When it is done, slice 1 stops for the owner's review.**

## Dependencies

- **Section 01 (domain model).** Provides the nine entities in `PBA.Domain.Entities.FormatPredictor`, `RetentionClass` (`Own = 0, Derived = 1, Metadata = 2, Statistics = 3, Text = 4`), `CohortStatus` (with `Vanished = 4`) and `DataSource` (`Unknown = 0` treated as live, `Fixture = 1`, `YouTubeApi = 2`).
- **Section 02 (persistence).** Provides the tables, the database-level `ON DELETE CASCADE` from `CohortChannel` to its metadata, snapshots and decisions and from `DiscoveryRun` to its hits, the timestamp indexes, the `DbSet`s, and the reusable `ChannelAnalyticsDbFixture` for Testcontainers Postgres.
- **Section 03 (options).** Provides `FormatPredictorOptions` (`DerivedMetricsApproved`, `ConfirmApprovalRevoked`, `Retention`) and `FormatPredictorRetentionOptions` (`SafetyMarginDays`, `UnapprovedDays`, `MetadataDays`, `TextDays`, `ConfirmationDays`, `ApprovedMonths`, `OwnTableDays`), validated at startup. Validation guarantees that the margin is at least 1 and below every day clock, that each 30-day clock is at most 30, that `ApprovedMonths` is between 1 and 36, and that approval always carries a reference.
- **Section 04 (data seam).** Provides `PublicChannelErrorCodes.RetentionUnhealthy`, which the collector uses when this section's health verdict is unhealthy. This section doesn't use the code itself.
- **Section 05 (quota guard, gate, `AddFormatPredictorDependencies`).** This section adds its registrations **inside** section 05's `AddFormatPredictorDependencies` method. Nothing else in section 05 is used here.
- **Blocks:** section 08 (the collector checks `IRetentionHealth`) and section 10 (the status endpoint reports the last run and the health verdict).

## Background

### Why retention exists and why it can't be switched off

YouTube's data rules (the policy notes) say:

- other channels' data may be kept **30 days at most**, unless YouTube approves PBA as an audited analytics client;
- once approved, statistics and derived data may be kept **up to 36 months**;
- text (titles) and metadata always stay on the 30-day rule;
- stored statistics need a check **every 30 days** that the item still exists.

So retention runs whether or not the feature is enabled. Switching the feature off must never stop expiry. If retention is failing, collection refuses to run.

### Data classes: every row has exactly one clock

Each table belongs to exactly one retention class, and retention only ever deletes **whole rows**. Key rows hold only IDs and PBA's own derived facts. Metadata and statistics are separate child rows of a key row, so the 30-day metadata clock can never delete long-lived statistics.

| Entity (table) | Class | Clock property | Rule |
| --- | --- | --- | --- |
| `FormatDefinition` (`FormatDefinitions`) | Own | `CreatedAt` | **Kept indefinitely** (not YouTube data) |
| `QuotaLedgerEntry` (`QuotaLedgerEntries`) | Own | `At` | `OwnTableDays` (400) minus margin |
| `RetentionRun` (`RetentionRuns`) | Own | `StartedAt` | `OwnTableDays` (400) minus margin |
| `CohortChannel` (`CohortChannels`, key row) | Derived | `FirstFoundAt` | 30 days unapproved; `ApprovedMonths` once approved |
| `EnrolmentDecision` (`EnrolmentDecisions`) | Derived | `DecidedAt` | as above |
| `DiscoveryRun` (`DiscoveryRuns`) | Derived | `RanAt` | as above |
| `DiscoveryHit` (`DiscoveryHits`) | Derived | `FoundAt` | as above |
| `CohortChannelMetadata` (`CohortChannelMetadata`) | Metadata | `RefreshedAt` | `MetadataDays` (30) minus margin, **approval never lengthens it** |
| `CohortChannelSnapshot` (`CohortChannelSnapshots`) | Statistics | `CapturedAt` | 30 days unapproved. Approved: `ApprovedMonths`, **and only while the parent's `LastConfirmedAt` is within `ConfirmationDays`**. Always deleted at once when the parent is `Vanished`. |
| *(none in slices 1–2)* | Text | | `TextDays` (30) minus margin, always |

`CohortChannel.LastConfirmedAt` is nullable on purpose. It is a parent-confirmation check used by the statistics rule, and it is never a registry clock.

The confirmation rule turns the policy's "verify every 30 days" duty into something that enforces itself. If the existence check (built in slice 3) stops running, the long-lived statistics delete themselves instead of going stale.

**Safety margin.** Every limit is applied as *limit minus `SafetyMarginDays`* (default 1). For a 30-day rule the sweep deletes at 29 days, so an hourly sweep plus a short outage never crosses day 30.

**`Source` gives no exemption.** Fixture rows and `Unknown` rows follow exactly the same clocks as live rows. The sweeper **never filters on `Source`**. Tests control row age with `TimeProvider`, never by exempting fixtures.

## Plan gaps resolved in this section

1. **Layering.** The plan writes `RetentionPolicy.CutoffFor(RetentionClass, bool approved, RetentionOptions, DateTimeOffset now)` and puts it in `PBA.Application`. But `PBA.Application.csproj` references only `PBA.Domain`, and the options class lives in `PBA.Infrastructure.Configuration` (section 03). The Application test project references Infrastructure, so the tests would not reveal the break; only the production build would.
   - **Resolution:** an Application-layer value record, `RetentionLimits`, carries the seven limits.
   - The sweeper maps `FormatPredictorRetentionOptions` onto it.
   - No existing options or settings types live in Application (`src/PBA.Application` has none), so this introduces no conflicting pattern.
2. **`Own` has two behaviours.** `FormatDefinition` is kept indefinitely, while the ledger and run log expire at `OwnTableDays`. A class-only signature can't express that, so `CutoffFor_OwnWithNoLimit_ReturnsNull` couldn't pass.
   - **Resolution:** each registry entry is a `RetentionRule` with a `KeptIndefinitely` flag.
   - A second `CutoffFor` overload takes the rule and returns null when the flag is set.
3. **The confirmation cutoff.** The approved-statistics "parent confirmed within `ConfirmationDays`" check is a second computation that the plan's signature doesn't cover. **Resolution:** `RetentionPolicy.ConfirmationCutoff(limits, now)`.
4. **The downgrade guard must be sticky.** Suppose a guarded run recorded `ApprovedAtRun = false` (the current config) and the next run looked only at `ApprovedAtRun`. The guard would switch itself off after one run, and run 2 would mass-delete.
   - **Resolution:** the guard triggers when the last completed run has `ApprovedAtRun || ApprovalDependentDeletesSkipped`.
   - A new test, `Sweep_ApprovalDropped_GuardPersistsAcrossRuns`, covers it.
5. **Section 10 needs the health verdict, but its MediatR query lives in Application.** **Resolution:** an `IRetentionHealth` interface and a `RetentionHealthVerdict` record go in Application. The implementation, `RetentionHealth`, stays in Infrastructure, where the plan's file list puts it.

---

## Tests first

Conventions:

- xUnit 2.9.3, Moq, and names in `Method_Scenario_Result` form, with Arrange-Act-Assert.
- No test reads the wall clock.
- Time comes from the existing `FixedClock` (`tests/PBA.Infrastructure.Tests/Publishing/FixedClock.cs`, an `internal sealed class FixedClock(DateTimeOffset now) : TimeProvider`). **Don't modify `FixedClock.cs` in this section**, because section 05 may be extending it in parallel. Where a test needs a later instant, construct a new `FixedClock`, and a new sweeper or service, for that pass. If section 05 has added `Advance`, you may use it instead.
- Every `DateTimeOffset` written to Postgres must have a **zero offset**, because Npgsql rejects non-UTC offsets for `timestamptz`.
- Docker must be running. Like the existing persistence tests, the Postgres tests **fail rather than skip** without it.
- `IOptionsMonitor<FormatPredictorOptions>` in tests is a Moq mock whose `CurrentValue` returns a hand-built options object. Tests bypass the startup validator, so build valid values. When approved, set `ApprovalReference` too.

### Policy (pure): `tests/PBA.Application.Tests/FormatPredictor/RetentionPolicyTests.cs`

Use **non-default** limits in the theory so each class is attributable, for example margin 2, Unapproved 20, Metadata 25, Text 28, Confirmation 27, ApprovedMonths 12 and Own 100. Use a fixed `now` such as `2026-07-15T12:00Z`.

- `CutoffFor_EachClass_AppliesLimitMinusMargin`: a `[Theory]` over every `RetentionClass` and both approval states. The expected values are:

  | Class | Unapproved | Approved |
  | --- | --- | --- |
  | Derived | `now - (Unapproved - margin)` days | `now.AddMonths(-ApprovedMonths).AddDays(margin)` |
  | Statistics | `now - (Unapproved - margin)` days | `now.AddMonths(-ApprovedMonths).AddDays(margin)` |
  | Metadata | `now - (Metadata - margin)` days | same as unapproved |
  | Text | `now - (Text - margin)` days | same as unapproved |
  | Own | `now - (Own - margin)` days | same as unapproved |

- `CutoffFor_StatisticsUnapproved_Is30DaysMinusMargin`: with the defaults (30 days, margin 1), the result is `now - 29 days`.
- `CutoffFor_StatisticsApproved_IsConfiguredMonths`: with the defaults (36 months, margin 1), the result is `now.AddMonths(-36).AddDays(1)`.
- `CutoffFor_DerivedUnapproved_Is30DaysMinusMargin`.
- `CutoffFor_MetadataApproved_Still30DaysMinusMargin`: approval never lengthens the metadata clock. Assert the same for `Text`.
- `CutoffFor_OwnWithNoLimit_ReturnsNull`: calling the rule overload with `RetentionRegistry.Rules[typeof(FormatDefinition)]` returns null, approved or not. Calling it with the `QuotaLedgerEntry` rule returns `now - (Own - margin)`.
- `ConfirmationCutoff_IsConfirmationDaysMinusMargin` (added by this section): `now - (ConfirmationDays - margin)` days.

### Coverage: `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionCoverageTests.cs`

- `EveryFormatPredictorEntity_HasRetentionRule_WithNonNullableTimestamp`
  - Build the real relational model without connecting, with `new DesignTimeDbContextFactory().CreateDbContext([])`, and walk `db.Model.GetEntityTypes()`.
  - For **every** entity type whose CLR type's namespace is `PBA.Domain.Entities.FormatPredictor`, assert three things:
    - `RetentionRegistry.Rules` contains the type;
    - the rule's `TimestampProperty` names a property that exists on the CLR type;
    - that property's type is exactly `DateTimeOffset` (not `DateTimeOffset?`).
  - Apply no `Source` filter.
  - Also assert the reverse: every registry key is an entity in that namespace, so the registry has no stale entries.
  - Also assert that the walk found exactly nine entity types today. That is a tripwire against an empty walk passing vacuously; update the number when slice 3 adds entities.

### Sweeper: `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionSweeperTests.cs`

**Fixture and isolation.**

- Use `IClassFixture<ChannelAnalyticsDbFixture>` (from `tests/PBA.Infrastructure.Tests/Data/ChannelAnalyticsPersistenceTests.cs`; it exposes `DataSource`, `Options` and `CreateContext()`). Reference it; don't copy it.
- Each test class gets its own container, and methods within a class run serially.
- A sweep deletes table-wide by age, so one test's rows would be deleted or counted by another. **Every test starts by truncating the nine tables:**

  ```
  TRUNCATE "DiscoveryHits", "DiscoveryRuns", "EnrolmentDecisions", "CohortChannelMetadata",
           "CohortChannelSnapshots", "CohortChannels", "FormatDefinitions",
           "QuotaLedgerEntries", "RetentionRuns" CASCADE
  ```

  Run it with `ExecuteSqlRawAsync` from a helper. It is constant SQL with no input.

**Seeding.**

- Seed rows at exact ages relative to the test's `now`, for example `now - TimeSpan.FromDays(29) - TimeSpan.FromMinutes(1)`.
- `CohortChannel` needs a parent `FormatDefinition` (restrict FK), and `DiscoveryHit` needs a `DiscoveryRun`.
- Channel IDs start with `FIXTURE_` whenever `Source = Fixture`, because the check constraint rejects anything else.
- Snapshots of one channel need distinct `CapturedOn` days (a unique index).
- A small `internal` seeding helper in the test folder keeps tests short.

**Construction.** `new RetentionSweeper(fixture.CreateContext(), optionsMonitor, new FixedClock(now), NullLogger<RetentionSweeper>.Instance)`. Assert through a **fresh** context.

**Tests.**

- `Sweep_StatisticsUnapproved_DeletedAtLimitMinusMargin_KeptJustBefore`: unapproved, defaults. A snapshot whose `CapturedAt` is 1 minute older than `now - 29d` is deleted. One 1 minute younger survives. The parent channels are young.
- `Sweep_StatisticsApproved_KeptPast30Days_WhileParentConfirmed`: approved. A snapshot 60 days old whose parent has `LastConfirmedAt = now - 2d` survives.
- `Sweep_StatisticsApproved_DeletedWhenParentUnconfirmedFor30Days`: approved. Snapshots of a parent with `LastConfirmedAt` older than `now - (ConfirmationDays - margin)` are deleted, and so are snapshots of a parent with `LastConfirmedAt = null` (treated as unconfirmed). Snapshots of a recently confirmed parent survive.
- `Sweep_VanishedParent_ChannelSnapshotsDeleted_KeyRowAndDecisionsKept`: a young `Vanished` channel with young snapshots and decisions. The snapshots are gone; the key row and decisions remain. Run it both approved and unapproved.
- `Sweep_MetadataNotRefreshed_Deleted_StatisticsSurvive`: approved. Metadata with `RefreshedAt` past `now - 29d` is deleted. The same channel's 40-day-old snapshots (parent recently confirmed) and the key row survive. This proves the clocks are decoupled.
- `Sweep_DerivedPastCutoff_KeyRowDeleted_ChildrenCascade`: unapproved. A channel with `FirstFoundAt` past the cutoff is gone, and its young metadata, snapshots and decisions went with it through the database cascade. An old `DiscoveryRun` is gone along with its hits. Young derived rows survive.
- `Sweep_OwnTables_LedgerAndRunsOlderThan400Days_Deleted_FormatsKept`:
  - `QuotaLedgerEntry` and `RetentionRun` rows older than `now - 399d` are deleted, and younger ones survive.
  - A `FormatDefinition` with `CreatedAt` five years ago survives. Give it no channels or runs, so the restrict FK isn't what saves it.
  - The run being written by this sweep is never deleted.
- `Sweep_FixtureRows_FollowSameClocks`: the same seed as the statistics and derived tests, all `Source = Fixture` with `FIXTURE_` IDs. The same rows are deleted.
- `Sweep_UnknownSource_TreatedAsLive`: the same, with `Source = Unknown`.
- `Sweep_OneTableFails_OthersSwept_FailedTablesRecorded`:
  - Build the sweeper's context with options over `fixture.DataSource` plus `.AddInterceptors(new FailingDeleteInterceptor("CohortChannelMetadata"))`, using the same `UseNpgsql(dataSource, o => o.UseVector())` shape as the fixture.
  - The interceptor is a test-only `DbCommandInterceptor` that throws when `command.CommandText` starts with `DELETE FROM "CohortChannelMetadata"`.
  - `ExecuteDeleteAsync` runs as a non-query, so override `NonQueryExecutingAsync`, and the sync `NonQueryExecuting` for safety. The test proves itself: if the interceptor never fires, the stale metadata row gets deleted and the test fails. If that happens, check which interception method EF used.
  - Seed stale metadata under a **young** channel, so no cascade can remove it, plus expired snapshots and derived rows.
  - Assert: the stale metadata survives; the expired rows in the other tables are gone; `FailedTables` equals `["CohortChannelMetadata"]`; `CompletedAt` is set; `DeletedByTable` has entries for the other tables.
- `Sweep_RecordsDeletedCountsPerTable`:
  - Seed known numbers of expired rows per table, and run a clean, unguarded sweep.
  - `DeletedByTable` equals the seeded counts for directly deleted rows. Rows removed by a database cascade are **not** counted.
  - **Coverage tripwire:** `DeletedByTable` has a key, even when its count is 0, for every registry entry that isn't `KeptIndefinitely`, keyed by that entity's table name. A registered entity the sweeper forgets therefore fails here, even though the coverage test passes.
  - `FailedTables` is empty, and `ApprovalDependentDeletesSkipped` is false.
- `Sweep_ApprovalDropped_SkipsApprovalDependentDeletes_UntilRevocationConfirmed`:
  - Seed a previous **completed** `RetentionRun` with `ApprovedAtRun = true`.
  - The config is now unapproved, with `ConfirmApprovalRevoked = false`.
  - Seed 60-day-old statistics (parent confirmed recently), 60-day-old derived rows, stale metadata, and young snapshots under a `Vanished` parent.
  - After the sweep:
    - the approval-age statistics and derived rows survive;
    - the stale metadata and the vanished-parent snapshots are deleted;
    - the new run has `ApprovedAtRun = false`, `ApprovalDependentDeletesSkipped = true` and `CompletedAt` set.
- `Sweep_ApprovalDropped_GuardPersistsAcrossRuns` (added by this section): continue from the previous scenario. Run a **second** sweep at `now + 1h`, still unapproved and unconfirmed. It also skips, with `ApprovalDependentDeletesSkipped = true` again, and the 60-day rows still survive.
- `Sweep_ApprovalRevocationConfirmed_DeletesNormally`: the same seed and previous approved run, with `ConfirmApprovalRevoked = true`. The unapproved clocks apply: the 60-day statistics and derived rows are deleted, and the run records `ApprovalDependentDeletesSkipped = false`. A further run is then unguarded even if `ConfirmApprovalRevoked` is set back to false, because the last completed run is neither approved nor skipped.
- `Sweep_IncompleteRun_IgnoredByGuard` (added by this section): the newest `RetentionRun` has `ApprovedAtRun = true` but `CompletedAt = null`, and the newest completed run is unapproved. The sweep is unguarded and deletes normally.

### Hosted service: `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorRetentionServiceTests.cs`

Its own `IClassFixture<ChannelAnalyticsDbFixture>` and the same truncate-first helper. Build a small real `ServiceCollection`:

- `ApplicationDbContext` (scoped) over `fixture.Options`;
- a mocked `IOptionsMonitor<FormatPredictorOptions>`;
- `RetentionSweeper` (scoped);
- `TimeProvider` set to a `FixedClock`;
- `NullLogger`s.

Real services are preferred over mocks; mock the scope factory only where a test needs a failure.

- `RetentionService_RunsAtStartup_AndWhenFeatureDisabled`: options with `Enabled = false`. Call `StartAsync`, then poll a fresh context (every 100 ms, for up to 30 s) until a `RetentionRun` with `CompletedAt` set appears, then call `StopAsync`. The first pass runs before any delay, so the one-hour wait never elapses during the test.
- `RetentionService_AfterDowntime_FirstRunCatchesUp`:
  - At `T0`, seed rows that are just inside their cutoffs (for example snapshots, derived rows and metadata 28 days old, and ledger rows 398 days old).
  - Construct the service with `new FixedClock(T0 + 3 days)` and call `RunPassAsync` once.
  - Every row now past its cutoff is gone in that single pass.
- `RetentionService_SweeperThrows_LoopContinues`:
  - Use a mocked `IServiceScopeFactory`. The first `CreateScope()` returns a scope whose provider throws `InvalidOperationException` when the sweeper is resolved. The second returns a real scope.
  - The first `RunPassAsync` completes without throwing and logs the error.
  - The second `RunPassAsync` writes a completed `RetentionRun`.

### Health: `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionHealthTests.cs`

Use EF InMemory, because no `ExecuteDeleteAsync` is involved, and a `FixedClock`.

- `RetentionHealth_NoRunYet_Unhealthy`: with an empty table, `IsHealthy` is false, the reason names "no completed retention run", and `LastCompletedRun` is null.
- `RetentionHealth_StaleOrFailedLastRun_CollectorRefuses`, as one test or a theory:
  - last completed run 26 h 1 min old (by `CompletedAt`): unhealthy, and the reason states the age;
  - exactly 26 h old: healthy (the boundary is "older than 26 hours");
  - a fresh run with `FailedTables = ["X"]`: unhealthy, and the reason lists the failed tables;
  - a fresh clean run: healthy;
  - a newer run with `CompletedAt = null` beside an older completed one: the incomplete run is ignored, and the verdict is based on the completed run;
  - a fresh clean run with `ApprovalDependentDeletesSkipped = true`: still **healthy**, because a skip is a visible warning and not a failure. The status endpoint surfaces it.

**Section gate:** all of the above pass, and the existing host and `WebApplicationFactory` test suites still pass. In those suites the new hosted service's first pass fails on InMemory (no `ExecuteDeleteAsync`). It must be caught and logged, never fatal.

---

## Implementation

### 1. `RetentionLimits`: `src/PBA.Application/Features/FormatPredictor/Retention/RetentionLimits.cs`

Namespace `PBA.Application.Features.FormatPredictor.Retention`.

```csharp
/// <summary>The configured retention limits, as plain values the Application layer can use.
/// Mapped from FormatPredictorRetentionOptions (Infrastructure) by the sweeper; startup
/// validation has already guaranteed every limit is within policy.</summary>
public sealed record RetentionLimits(
    int SafetyMarginDays, int UnapprovedDays, int MetadataDays, int TextDays,
    int ConfirmationDays, int ApprovedMonths, int OwnTableDays);
```

### 2. `RetentionRule` and `RetentionRegistry`: same folder

```csharp
/// <summary>How one entity expires: its class, the name of its non-nullable DateTimeOffset
/// clock property, and whether it is kept indefinitely (FormatDefinition only).</summary>
public sealed record RetentionRule(RetentionClass Class, string TimestampProperty, bool KeptIndefinitely = false);

public static class RetentionRegistry
{
    /// <summary>Every FormatPredictor entity. The coverage test fails if one is missing.</summary>
    public static IReadOnlyDictionary<Type, RetentionRule> Rules { get; }
}
```

Build `Rules` once, from the nine entries in the Background table. Use `nameof(...)` for the property names, for example `[typeof(CohortChannelSnapshot)] = new(RetentionClass.Statistics, nameof(CohortChannelSnapshot.CapturedAt))`. `FormatDefinition` is the only entry with `KeptIndefinitely: true`. `RetentionRun`'s clock is `StartedAt`, not the nullable `CompletedAt`.

### 3. `RetentionPolicy`: same folder, pure and static

```csharp
public static class RetentionPolicy
{
    /// <summary>Delete-before instant for a class: limit minus SafetyMarginDays. Rows whose clock is
    /// strictly earlier are deleted. Approval lengthens only Derived and Statistics.</summary>
    public static DateTimeOffset CutoffFor(RetentionClass retentionClass, bool approved, RetentionLimits limits, DateTimeOffset now);

    /// <summary>Null when the rule is kept indefinitely; otherwise CutoffFor(rule.Class, ...).</summary>
    public static DateTimeOffset? CutoffFor(RetentionRule rule, bool approved, RetentionLimits limits, DateTimeOffset now);

    /// <summary>Approved statistics survive only while the parent's LastConfirmedAt is at or after this.</summary>
    public static DateTimeOffset ConfirmationCutoff(RetentionLimits limits, DateTimeOffset now);
}
```

Rules:

- **Day-based clocks:** `now.AddDays(-(limitDays - SafetyMarginDays))`.
- **Approved Derived and Statistics:** `now.AddMonths(-ApprovedMonths).AddDays(SafetyMarginDays)`.
- **Metadata** uses `MetadataDays` and **Text** uses `TextDays`, whatever the approval state.
- **Own** uses `OwnTableDays`.
- Use an exhaustive `switch` over `RetentionClass`. An unknown value throws `ArgumentOutOfRangeException`; it is a programming error and can't come from configuration.

### 4. Health contract (Application)

- `src/PBA.Application/Common/Interfaces/IRetentionHealth.cs`:

  ```csharp
  public interface IRetentionHealth
  {
      /// <summary>"Can't delete, don't collect": the collector refuses to run unless this is healthy.</summary>
      Task<RetentionHealthVerdict> CheckAsync(CancellationToken ct);
  }
  ```

- `src/PBA.Application/Features/FormatPredictor/Retention/RetentionHealthVerdict.cs`:

  ```csharp
  public sealed record RetentionHealthVerdict(bool IsHealthy, string? Reason, RetentionRun? LastCompletedRun);
  ```

  `LastCompletedRun` lets section 10 show the failed tables, the counts and the skipped-deletes flag without a second query.

### 5. `RetentionHealth`: `src/PBA.Infrastructure/Services/FormatPredictor/RetentionHealth.cs`

- `public sealed class RetentionHealth(ApplicationDbContext db, TimeProvider timeProvider) : IRetentionHealth`.
- `private static readonly TimeSpan MaxAge = TimeSpan.FromHours(26)`. This is a constant, **not** an option.
- Load the last completed run: `RetentionRuns.Where(r => r.CompletedAt != null).OrderByDescending(r => r.CompletedAt).FirstOrDefaultAsync(ct)`, with `AsNoTracking`.
- Then apply a pure `internal static RetentionHealthVerdict Evaluate(RetentionRun? lastCompleted, DateTimeOffset now)`:
  - no run means unhealthy;
  - `now - CompletedAt > MaxAge` means unhealthy, with a reason that states the age;
  - a non-empty `FailedTables` means unhealthy, with a reason that lists them;
  - otherwise healthy, with a null reason.
- `ApprovalDependentDeletesSkipped` does not make the verdict unhealthy.
- The collector (section 08) maps an unhealthy verdict to `PublicChannelErrorCodes.RetentionUnhealthy`; that isn't done here.

### 6. `RetentionSweeper`: `src/PBA.Infrastructure/Services/FormatPredictor/RetentionSweeper.cs`

```csharp
public sealed class RetentionSweeper(
    ApplicationDbContext db,
    IOptionsMonitor<FormatPredictorOptions> optionsMonitor,
    TimeProvider timeProvider,
    ILogger<RetentionSweeper> logger)
{
    /// <summary>One full pass. Each table is isolated; a failing table is logged, recorded in
    /// FailedTables, and the pass continues. CompletedAt is written last.</summary>
    public Task<RetentionRun> SweepAsync(CancellationToken ct);
}
```

**Setup (in order):**

1. Read `options = optionsMonitor.CurrentValue` and `now = timeProvider.GetUtcNow()`. Map `options.Retention` to `RetentionLimits` with a private static method.
2. Set `approved = options.DerivedMetricsApproved`. Approval is this flag alone, independent of `Enabled`; startup validation guarantees a reference whenever it is true.
3. **Downgrade guard.** Load the last completed run (by `CompletedAt` descending, `AsNoTracking`; incomplete runs are ignored). The guard is active when **all** of these hold:
   - `!approved`;
   - `!options.ConfirmApprovalRevoked`;
   - that run exists and has `ApprovedAtRun || ApprovalDependentDeletesSkipped`.

   When the guard is active, log at **Error** level that approval-dependent rows are held at the approved limits until `FormatPredictor:ConfirmApprovalRevoked` is set. Steps 2 and 4 still run, with `approved: true`, so the 36-month cap and the re-confirmation rule keep applying (revised at the slice 1 review; skipping them left the data unbounded). The skip flag carries forward, which is what keeps the guard on until the owner confirms.
4. Insert the new `RetentionRun` (`StartedAt = now`, `ApprovedAtRun = approved`, `CompletedAt = null`) and **save it at once**. That way a crash mid-pass leaves visible evidence of an incomplete run, which health and the guard both ignore.

**Steps.** Each table's statement or statements run through one helper. The helper:

- runs each `ExecuteDeleteAsync` with **no wrapping transaction**, so each statement commits on its own;
- adds the deleted row count to that table's entry in `DeletedByTable`;
- on an exception other than `OperationCanceledException`, logs an error naming the table, adds the table name to `FailedTables` once, and carries on with the next step.

Cancellation is rethrown. Table names come from the EF model (`db.Model.FindEntityType(typeof(T))!.GetTableName()`), so `DeletedByTable` keys, `FailedTables` entries and the coverage tripwire all use the same names. Where a table has two statements (snapshots), their counts are **summed** under the one table name. A table with a failed statement keeps the count of the statements that succeeded.

| Step | Table and predicate | Runs in guard mode? |
| --- | --- | --- |
| 1 | `CohortChannelSnapshots` whose parent `CohortChannel` has `Status == Vanished` (an `Any` subquery on `CohortChannels`) | **Yes** |
| 2 | `CohortChannelSnapshots` with `CapturedAt < CutoffFor(Statistics, approved)`. When approved, also: parent `LastConfirmedAt == null` **or** `< ConfirmationCutoff`. A null `LastConfirmedAt` counts as unconfirmed, because the evaluator always sets it in the same save as the snapshot, so null means the existence duty can't be shown. | **No** (approval-dependent) |
| 3 | `CohortChannelMetadata` with `RefreshedAt < CutoffFor(Metadata)` | **Yes** |
| 4 | Derived, children before key rows: `DiscoveryHits` (`FoundAt`), `DiscoveryRuns` (`RanAt`), `EnrolmentDecisions` (`DecidedAt`), then `CohortChannels` (`FirstFoundAt`) last, each `< CutoffFor(Derived, approved)`. Database cascades take any remaining children; cascaded rows are not counted. | **No** (approval-dependent) |
| 5 | Own: `QuotaLedgerEntries` (`At`) and `RetentionRuns` (`StartedAt`), each `< CutoffFor(rule)`. `FormatDefinitions` is skipped because its rule is `KeptIndefinitely`. The current run is young, so it is never caught. | **Yes** |
| (Text) | No Text tables exist in slices 1–2. When slice 3 or 4 adds one, its delete runs in guard mode too, because the Text clock never depends on approval. | **Yes** |

Every predicate is a strict `<` against the cutoff, and **no predicate mentions `Source`**. Fixture and `Unknown` rows expire exactly like live rows.

**Finish:**

- Set `ApprovalDependentDeletesSkipped = guardActive`, then `DeletedByTable`, `FailedTables` and `CompletedAt = timeProvider.GetUtcNow()`, **last**. Save, and return the run.
- `DeletedByTable` and `FailedTables` are read-only interfaces on the entity. Accumulate in a local `Dictionary` and `List`, then assign.
- In a clean, unguarded run, every non-kept registry entry has a `DeletedByTable` key (0 when nothing expired). A guarded run has the same keys, because steps 2 and 4 still run at the approved limits.

Keep `SweepAsync` itself short. One private method per step, plus the isolation helper, keeps the file well under 400 lines.

### 7. `FormatPredictorRetentionService`: `src/PBA.Infrastructure/Services/FormatPredictor/FormatPredictorRetentionService.cs`

```csharp
public sealed class FormatPredictorRetentionService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<FormatPredictorRetentionService> logger) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    // Loop: RunPassAsync first (startup), then Task.Delay(Interval, timeProvider, stoppingToken), repeat.
    protected override Task ExecuteAsync(CancellationToken stoppingToken);

    /// <summary>One pass in its own scope. Any non-cancellation exception is logged and swallowed,
    /// so a failed pass never ends the loop; the next pass runs an hour later.</summary>
    internal Task RunPassAsync(CancellationToken ct);
}
```

- It follows the shape of `ChannelMetricPollingService`: a scope per pass and a `catch (Exception ex) when (ex is not OperationCanceledException)`. It differs in two ways:
  - The **first pass runs before any delay**, so a host that was down for days catches up at once. Every cutoff is computed from "now", so a single pass deletes everything overdue.
  - Time comes from the injected `TimeProvider`, using the `Task.Delay(TimeSpan, TimeProvider, CancellationToken)` overload. Never use `DateTimeOffset.Now`, which the poller does.
- **It does not inject or read `FormatPredictorOptions` at all.** Retention runs regardless of `Enabled`, so switching the feature off can never stop expiry.
- `RunPassAsync` resolves `RetentionSweeper` from the scope and calls `SweepAsync`. After the pass, log at Information level the run's counts, and if any, the failed tables and the skip flag.

### 8. Registration

Section 05 owns `AddFormatPredictorDependencies` in `src/PBA.Infrastructure/DependencyInjection.cs`. Add these three lines inside it:

```csharp
services.AddScoped<RetentionSweeper>();
services.AddScoped<IRetentionHealth, RetentionHealth>();
services.AddHostedService<FormatPredictorRetentionService>();
```

- `TimeProvider` is already registered as a singleton (`services.AddSingleton(TimeProvider.System)`). Don't register it again.
- `ApplicationDbContext` is the existing scoped context. The sweeper doesn't need the `IDbContextFactory` that section 02 added for the quota guard.
- In existing host and `WebApplicationFactory` tests that swap in InMemory, the first pass's `ExecuteDeleteAsync` throws. `RunPassAsync` catches and logs it, and the suites stay green. Confirm this as part of the section gate.

---

## Files

| Action | Path |
| --- | --- |
| Create | `src/PBA.Application/Features/FormatPredictor/Retention/RetentionLimits.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Retention/RetentionRule.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Retention/RetentionRegistry.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Retention/RetentionPolicy.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Retention/RetentionHealthVerdict.cs` |
| Create | `src/PBA.Application/Common/Interfaces/IRetentionHealth.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/RetentionSweeper.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/RetentionHealth.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/FormatPredictorRetentionService.cs` |
| Modify | `src/PBA.Infrastructure/DependencyInjection.cs` (three registrations inside `AddFormatPredictorDependencies`) |
| Create | `tests/PBA.Application.Tests/FormatPredictor/RetentionPolicyTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionCoverageTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionSweeperTests.cs` (+ an `internal` seeding/truncate helper and `FailingDeleteInterceptor` in the same folder) |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorRetentionServiceTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionHealthTests.cs` |

Don't touch `tests/PBA.Infrastructure.Tests/Publishing/FixedClock.cs`, compose files or `.env`. No deploy and no applied migration without the owner's go-ahead.

## Done when

- `dotnet build PBA.slnx` passes with warnings as errors, including the production build of `PBA.Application`, which proves no Infrastructure type leaked into it.
- `dotnet test PBA.slnx` passes with Docker running: every test above, plus the existing persistence, cutover, host and `WebApplicationFactory` suites.
- The API starts locally with the default configuration. Within seconds, a completed `RetentionRun` row exists, written with `Enabled = false`.
- **Slice 1 review stop.** Slice 1 is complete. Stop for the owner's review before any slice 2 section starts.
