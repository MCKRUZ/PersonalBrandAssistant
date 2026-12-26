# Section 08: Discovery Collector

## What this section builds

This section adds the first part of the Format Predictor that spends search quota. It has four parts:

1. **`FormatPredictorCollectorService`**: a hosted service that wakes hourly and runs at most one collection pass per quota day. It refuses to run while the feature is disabled or retention is unhealthy.
2. **`ICollectorStep`**: a small seam. Each pass runs an ordered list of steps. This section adds the first step (discovery). Section 09 adds enrolment as the second step, and slice 3 adds tracking after that.
3. **`DiscoveryPlanner`**: a pure function. It decides which format queries to search today, in what order, and how deep to page, within the remaining daily search budget.
4. **`DiscoveryStep`**: runs the plan against `IPublicChannelDataSource`. It records every search (a `DiscoveryRun`) and every hit (`DiscoveryHit`), and turns channels it has never seen into `CohortChannel` rows with `Status = Candidate`.

It also changes one line of section 05's registration, so that the fixture world's channels answer the same queries that the seeded formats search for.

## Why

The predictor needs a cohort of small, new channels per format ("stratum"), found by searching recent uploads. Discovery is the only search-quota consumer. It must:

- search the emptiest strata first, so every format fills toward its target;
- never plan more searches than the day's remaining search budget (the quota guard still enforces the hard limit);
- always search in date order with a fixed recency window, so the cohort is not biased toward already-popular videos;
- refuse to collect anything when retention is unhealthy ("can't delete, don't collect");
- survive partial failures: one bad search or one failed save must not lose the rest of the pass.

Relevance-ordered discovery was considered and deliberately not built. The seam has no order parameter, so date order is the only option.

## Background (everything this section relies on)

### Entities (already exist in `src/PBA.Domain/Entities/FormatPredictor/`)

- **`FormatDefinition`**: `Id`, `Key` (required, init), `Name`, `Description`, `ExpectedLength`, `SearchQueries` (`IReadOnlyList<string>`), `AiFeasibility`, `WorkPerVideo`, `RatingStatus`, `IsActive`, `CreatedAt`.
- **`DiscoveryRun`**: `Id`, `FormatDefinitionId`, `Query` (required), `PublishedAfter`, `RanAt`, `ResultCount`, `Source`. Every property is init-only, so build the run after the search call returns. The database caps `Query` at 500 characters.
- **`DiscoveryHit`**: `Id`, `DiscoveryRunId`, `Rank`, `VideoId` (required), `ChannelId` (required), `FoundAt`, `Source`.
- **`CohortChannel`**:
  - init-only: `Id`, `ChannelId` (required), `StratumFormatId`, `FirstFoundAt` (the retention clock and the first-come-first-served order), `Source`;
  - settable: `Status`, `EnrolledAt`, `AgeAtEnrolmentDays`, `ReusedAccount`, `EvaluationCount`, `NextEvaluationAt`, `LastConfirmedAt`.
- **`QuotaLedgerEntry`**: `Id`, `QuotaDay` (`DateOnly`), `Bucket` (`QuotaBucket`), `Method`, `Units`, `Source` (`DataSource`), `Outcome` (`QuotaCallOutcome`), `At`.

### Enums (already exist in `src/PBA.Domain/Enums/`)

- `CohortStatus`: Candidate = 0, Deferred = 1, Enrolled = 2, Rejected = 3, Vanished = 4.
- `DataSource`: Unknown = 0, Fixture = 1, YouTubeApi = 2.
- `QuotaBucket`: Shared = 0, Search = 1, BatchGetStats = 2.
- `QuotaCallOutcome`: Reserved = 0, Succeeded = 1, Failed = 2, QuotaExceeded = 3.

### Database facts

- `CohortChannels.ChannelId` has a unique index.
- `CohortChannels` and `DiscoveryHits` have a check constraint: `"Source" <> 1 OR left("ChannelId", 8) = 'FIXTURE_'`. It uses `left(...)` and not `LIKE 'FIXTURE_%'` because `_` is a LIKE wildcard. Fixture channel IDs already carry the `FIXTURE_` prefix.
- The InMemory provider used in tests enforces neither the unique index nor the check constraint. Code that relies on uniqueness must check explicitly.
- `IAppDbContext` exposes the DbSets but not `ChangeTracker`. This section uses the concrete `ApplicationDbContext`, which is the pattern the existing `ChannelMetricPollingService` follows.

### The data-source seam (section 04, `src/PBA.Application/Common/Interfaces/`)

- `IPublicChannelDataSource` has `DataSource Source { get; }`, `SearchVideosAsync(SearchRequest, ct)`, `GetChannelsAsync(ids, ct)` (at most 50 IDs) and `GetUploadsPageAsync(playlistId, pageToken, ct)`. Each returns a `Result<T>`.
- `SearchRequest(string Query, DateTimeOffset PublishedAfter, string? PageToken)`. There is no order parameter: searches are always date-ordered.
- `SearchPage(Hits, NextPageToken)` and `SearchHit(VideoId, ChannelId)`.
- On failure the error code is `Errors[0]`, read with `PublicChannelErrorCodes.CodeOf(result)`. The codes are `QuotaExceeded`, `RateLimited`, `NotApproved`, `QuotaRefused`, `RetentionUnhealthy`, `NotFound` and `Upstream`.

### Fixtures (section 04)

- `SyntheticWorld.Generate(SyntheticWorldSpec { Seed, Anchor, Queries, ChannelCount, ... })` and `SyntheticWorld.FromChannels(...)`.
- Each `SyntheticChannel` has a `Queries` list. Search matching is ordinal, case-insensitive and exact.
- `FixturePublicChannelDataSource(SyntheticWorld, TimeProvider)` returns pages of 50.

### Quota and registration (section 05)

- `QuotaDay.For(instant)` returns the quota day (`DateOnly`, Pacific time).
- `IQuotaGuard` has `ReserveAsync` and `CompleteAsync` only. It has no read method, so discovery reads the ledger table directly to estimate its budget.
- `MeteredPublicChannelDataSource` logs each `search.list` call in the `Search` bucket at 1 unit. Search units therefore count calls.
- `PublicChannelDataSourceFactory` (internal static) has `FixtureWorldSeed = 20261222`.
- `AddFormatPredictorDependencies(IServiceCollection, IConfiguration)` registers the options, the singleton `IQuotaGuard`, a singleton `SyntheticWorld`, and a scoped factory-built `IPublicChannelDataSource`. The data source is scoped. Section 05 explicitly left it to this section to decide how the world's queries line up with the seeded format queries.
- Test helpers in `tests/PBA.Infrastructure.Tests/FormatPredictor/`:
  - `TestClock(start)`: a `TimeProvider` with `SetUtcNow` and `Advance`;
  - `InMemoryContextFactory`: an `IDbContextFactory<ApplicationDbContext>` over a shared `InMemoryDatabaseRoot`;
  - `ScriptedPublicChannelDataSource`: takes a `Source` and has per-method delegates or queues, per-method call counters, an optional hook that runs during a call, and can be scripted to throw.

### Options (section 03)

- `FormatPredictorOptions`: `Enabled`, `Source`, `Quota`, `Enrolment`, `Discovery`.
- `FormatPredictorQuotaOptions.SearchDailyCalls` defaults to 90.
- `FormatPredictorEnrolmentOptions.StratumTarget` defaults to 50.
- `FormatPredictorDiscoveryOptions.PublishedWithinDays` defaults to 7 and is its only property.
- The `FormatPredictorSource` enum has Fixture = 1 and YouTubeApi = 2. The validator rejects Enabled with Fixture in Production, so fixture runs are development-only.

### Retention (section 06)

- `IRetentionHealth.CheckAsync(ct)` returns `RetentionHealthVerdict(bool IsHealthy, string? Reason, RetentionRun? LastCompletedRun)`.
- The `RetentionHealth` implementation is scoped over `ApplicationDbContext` and works on InMemory. A missing completed run, a completed run older than 26 hours, or a run with `FailedTables` is unhealthy.
- `FormatPredictorRetentionService` is the loop shape to copy: `internal Task RunPassAsync(ct)`, the first pass before any delay, `Task.Delay(Interval, timeProvider, stoppingToken)`, and catching non-cancellation exceptions.
- Inherent to the retention policy (note it, don't solve it): without approval, the Derived clock deletes `CohortChannel`, `DiscoveryRun` and `DiscoveryHit` rows at 29 days. A deleted channel can later be found again and become a new Candidate.

### Format seed (section 07)

- `IFormatDefinitionSource.Load()` returns `IReadOnlyList<FormatDefinitionSeed>` (with `Key`, `SearchQueries` and other fields). It is registered as a singleton (`JsonFormatDefinitionSource`).
- The seed runs in a pre-Run block in `Program.cs`, so formats exist before hosted services start.
- There are 45 formats with about two queries each, roughly 90 queries in total, all unique across the file.

## Dependencies

- **Requires:**
  - section 02 (entities, migration, `IDbContextFactory<ApplicationDbContext>`);
  - section 03 (options and validator);
  - section 04 (seam, fixtures);
  - section 05 (`QuotaDay`, metered source, `AddFormatPredictorDependencies`, test helpers);
  - section 06 (`IRetentionHealth`);
  - section 07 (`IFormatDefinitionSource`, seeded formats).
- **Blocks:** section 09 (enrolment evaluator, registered as the second `ICollectorStep`) and section 10 (status endpoint, which can reuse this section's ledger-spend read and the health verdict).

## Tests first

All test files go in `tests/PBA.Infrastructure.Tests/FormatPredictor/`. Use `TestClock` for every clock and the InMemory provider for every database. Test names follow `Method_Scenario_Result` exactly as listed.

### `DiscoveryPlannerTests.cs` (pure, no database)

- **`Planner_EmptiestStrataFirst`**: three eligible formats with enrolled counts 10, 0 and 5. The plan's first round visits them in the order 0, 5, 10.
- **`Planner_FullStrataGetNoSearches`**: formats with `EnrolledCount == stratumTarget`, `EnrolledCount > stratumTarget`, or an empty `Queries` list get no planned search. When every format is full, the plan is empty even with a budget of 90. This also proves the planner terminates when nothing is eligible.
- **`Planner_NeverExceedsDailySearchCeiling`**: with eligible formats, the plan length equals the budget exactly (rounds continue until the budget is used). A budget of 0 and a negative budget both give an empty plan.
- **`Planner_TiesBrokenByLeastRecentlyRunThenKey`**: equal enrolled counts are ordered by `LastRunAt` ascending with null first, and fully equal formats by `Key` ordinal.
- **`Planner_QueriesRotateByDay_ExtraRoundsPageDeeper`**: one format with queries `[q0, q1]`:
  - budget 1 at rotation 0, 1 and 2 gives `q0`, `q1` and `q0`;
  - budget 4 at rotation 1 gives `(q1, 0)`, `(q0, 0)`, `(q1, 1)`, `(q0, 1)` as `(Query, PageIndex)`.

### `DiscoveryStepTests.cs` (InMemory, `TestClock`, `ScriptedPublicChannelDataSource` or the fixture source)

- **`Discovery_EveryHitRecordedWithQueryRankTime`**:
  - each successful call writes one `DiscoveryRun` with the call's `Query`, `PublishedAfter`, `RanAt` equal to the clock read before the call, `ResultCount` equal to the hit count, and `Source` equal to the data source's `Source`;
  - each hit is written with `Rank` 1..n in returned order, `FoundAt` equal to that `RanAt`, and the hit's `VideoId` and `ChannelId`;
  - hits for channels already in `CohortChannels` are recorded too.
- **`Discovery_AlwaysDateOrder`**: the captured `SearchRequest.PublishedAfter` equals `now - 7 days` exactly. A reflection check asserts that `SearchRequest`'s public instance properties are exactly `Query`, `PublishedAfter` and `PageToken`, so no order or relevance parameter can be added silently.
- **`Discovery_NewChannelBecomesCandidate_StratumIsFirstFindingFormat`**:
  - two formats both return channel X; one `CohortChannel` is created for X, and its `StratumFormatId` is the format that came first in plan order;
  - X has `Status = Candidate`, `FirstFoundAt` equal to that call's `RanAt`, the source's `Source`, `EvaluationCount = 0`, and null `NextEvaluationAt` and `LastConfirmedAt`;
  - a pre-seeded channel with `Status = Enrolled` that appears in the results is left unchanged.
- **`Discovery_BudgetIsCeilingMinusTodaysSearchSpend`**:
  - seed `QuotaLedgerEntry` rows: today's `Search` rows for the active source (mixed outcomes, all counted), today's rows for the other source, and yesterday's rows for the active source;
  - the number of search calls equals `SearchDailyCalls` minus today's active-source `Search` units;
  - a second case adds one of today's active-source `Search` rows with `Outcome = QuotaExceeded` (a closed bucket), and the step makes zero calls.
- **`Discovery_SearchQuotaCodes_StopStep_NoRunWritten`**: a theory over `QuotaRefused`, `QuotaExceeded`, `RateLimited` and `NotApproved`.
  - Two searches are planned and the first returns the code.
  - Exactly one search call is made, and no `DiscoveryRun`, `DiscoveryHit` or `CohortChannel` row is written.
  - The step returns normally and does not throw, so the collector goes on to later steps.
- **`Discovery_UpstreamFailure_SkipsSearch_OthersRecorded`**: format A's call returns `Upstream` (and, as a second case, `NotFound`); format B's call succeeds. A has no run, B's run, hits and candidates are recorded, and A's query gets no deeper-page call later in the pass.
- **`Discovery_SaveFailsForOneCall_LaterCallsStillRecorded`**: a `SaveChangesInterceptor` throws on the first save only. The first call's run, hits and candidates are absent. The second call's are present, and none of the first call's entities leaked into the second save, which proves the change tracker was cleared.
- **`Discovery_ExtraRoundFollowsPageToken_StopsWhenQueryExhausted`**: one format with one query and a budget of 3.
  - The first call returns `NextPageToken = "t1"`, and the second call is made with `PageToken = "t1"`.
  - The second call returns a null token, so the third planned entry is skipped without a call.
  - Exactly two runs are written.
- **`Discovery_InactiveFormat_NeverSearched`**: an inactive format with queries and zero enrolled channels is never searched. An active one is.
- **`Discovery_StratumCounts_FilteredByActiveSource`**:
  - the active source is Fixture;
  - format A has `StratumTarget` enrolled channels whose `Source` is YouTubeApi, so it counts as empty for Fixture and is searched;
  - format B has `StratumTarget` enrolled Fixture channels (IDs prefixed `FIXTURE_`), so it is full and is not searched.

### `FormatPredictorCollectorServiceTests.cs`

**Harness.** Build a real `ServiceCollection` with:

- a scoped `ApplicationDbContext` created from `InMemoryContextFactory`;
- the real `RetentionHealth` as `IRetentionHealth`;
- `TestClock` as `TimeProvider`;
- a mocked `IOptionsMonitor<FormatPredictorOptions>`;
- a scoped counting factory for `IPublicChannelDataSource` that increments a resolve counter and returns a `ScriptedPublicChannelDataSource`;
- the `ICollectorStep` registrations under test.

Build the provider with `ValidateScopes = true`, construct the collector from it, and drive `RunPassAsync` directly. Seed a completed `RetentionRun` (`CompletedAt = now`, no failed tables) unless the test says otherwise.

- **`Collector_Disabled_MakesNoCalls`**: with `Enabled = false`, the pass returns `Disabled`, with zero data-source resolves and zero calls. Then set `Enabled = true` on the same quota day: the next pass returns `Ran`, which proves a disabled pass does not mark the day.
- **`Collector_RetentionUnhealthy_MakesNoCalls`**: with no completed retention run, the pass returns `RetentionUnhealthy`, with zero data-source resolves and zero calls, and a warning is logged containing `PublicChannelErrorCodes.RetentionUnhealthy` and the reason. Then seed a fresh completed run: the next pass on the same quota day returns `Ran`, which proves the refusal did not mark the day.
- **`Collector_Enabled_RunsDiscoveryThenEnrolment`**:
  - register the real `DiscoveryStep` first and a test-only second step that calls `GetChannelsAsync`;
  - the pass returns `Ran`, and the search call happens before the `GetChannelsAsync` call (record call order through the scripted source's hooks);
  - section 09 re-points this test to the real `EnrolmentEvaluator`.
- **`Collector_RunsOncePerQuotaDay`**:
  - the first pass returns `Ran`; a second pass on the same quota day returns `AlreadyRanToday` and makes no further calls;
  - after `Advance` past Pacific midnight (keep the seeded retention run within 26 hours, or reseed it), the next pass returns `Ran`.
- **`Collector_StepThrows_LaterStepsStillRun`**: the first registered step throws `InvalidOperationException` and the second still runs. The pass returns `Ran`, and the exception is logged.

### `CollectorDependencyTests.cs`

**`Collector_IsOnlyHostedServiceDependingOnDataSource`** is defined so that it can fail.

- **(a) Constructor scan.**
  - Use reflection over all types, nested types included, in the `PBA.Infrastructure` and `PBA.Application` assemblies.
  - The set of types with a constructor parameter of type `IPublicChannelDataSource` must equal exactly {`MeteredPublicChannelDataSource`, `ApprovalGatedPublicChannelDataSource`, `DiscoveryStep`}. Section 09 adds `EnrolmentEvaluator` to this expected set.
  - Every member that is not one of the two wrappers must implement `ICollectorStep`.
  - Assert that the set is non-empty and contains `DiscoveryStep`.
- **(b) Hosted-service scan.** Build the real `AddInfrastructureDependencies` collection with a dummy connection string, as section 05's composition tests do.
  - `FormatPredictorCollectorService` is registered exactly once as an `IHostedService`.
  - No other `IHostedService` implementation type has a constructor parameter of type `IPublicChannelDataSource`, `ICollectorStep`, `IEnumerable<ICollectorStep>`, or any concrete step type.
  - Every `ICollectorStep` descriptor has `Lifetime == Scoped`.
- **Non-vacuity.** Run the same constructor inspector over a private nested sample hosted service in the test class that takes `IPublicChannelDataSource`, and assert that it is flagged. This proves the inspector can see a violation.
- **BASIS limit.** State this in the test's doc comment.
  - Reflection sees constructor parameters only. A service-locator call inside another hosted service's method body (for example `scope.ServiceProvider.GetRequiredService<IPublicChannelDataSource>()`) is invisible to this test.
  - Hosted services registered by factory or instance expose no implementation type, so the test cannot inspect them either.
  - An IL-token scan of method bodies was considered and not built.

### `FormatPredictorCompositionTests.cs` (add one test to the existing file)

- **`Composition_FixtureWorld_QueriesComeFromFormatSeed`**:
  - build the real `AddInfrastructureDependencies` collection with a dummy connection string and the real `JsonFormatDefinitionSource`, then resolve `SyntheticWorld`;
  - every channel's `Queries` is a subset of the seed file's queries (case-insensitive ordinal);
  - the set of queries used is non-empty;
  - the world has 10 times as many channels as there are distinct seed queries.

## Implementation

All new production files go in `src/PBA.Infrastructure/Services/FormatPredictor/`.

### 1. `ICollectorStep.cs`

```csharp
/// One unit of work in a collector pass. Steps run in DI registration order, each in the pass's scope.
public interface ICollectorStep
{
    string Name { get; }
    Task RunAsync(CancellationToken ct);
}
```

DI returns `IEnumerable<ICollectorStep>` in registration order. Registering `DiscoveryStep` first makes discovery run first. Section 09 registers `EnrolmentEvaluator` next, and slice 3 appends tracking.

### 2. `CollectorPassOutcome.cs`

```csharp
public enum CollectorPassOutcome { Disabled, RetentionUnhealthy, AlreadyRanToday, Ran }
```

### 3. `PlannerFormat.cs`, `PlannedSearch.cs` and `DiscoveryPlanner.cs`

One record per file:

```csharp
public sealed record PlannerFormat(Guid FormatId, string Key, IReadOnlyList<string> Queries, int EnrolledCount, DateTimeOffset? LastRunAt);
public sealed record PlannedSearch(Guid FormatDefinitionId, string Query, int PageIndex);
```

```csharp
public static class DiscoveryPlanner
{
    public static IReadOnlyList<PlannedSearch> Plan(
        IReadOnlyList<PlannerFormat> formats, int stratumTarget, int searchBudget, int rotation);
}
```

Rules:

- A budget of 0 or less gives an empty plan.
- A format is eligible when `Queries.Count > 0` and `EnrolledCount < stratumTarget`. With no eligible formats, return an empty plan (no loop).
- Order the eligible formats by `EnrolledCount` ascending, then `LastRunAt` ascending with null first, then `Key` ordinal.
- Build rounds r = 0, 1, 2 and so on. In each round, visit each eligible format in order and add `PlannedSearch(format.FormatId, Queries[(rotation + r) % n], r / n)`, where n is that format's query count. Stop as soon as the plan holds `searchBudget` entries.
- The caller passes `rotation = QuotaDay.For(now).DayNumber`. A format that gets one search a day therefore rotates through its queries day by day, and extra rounds go a page deeper on the same queries.

### 4. `DiscoveryStep.cs`

```csharp
public sealed class DiscoveryStep(
    ApplicationDbContext db,
    IPublicChannelDataSource source,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider,
    ILogger<DiscoveryStep> logger) : ICollectorStep
{
    public string Name => "Discovery";
    public Task RunAsync(CancellationToken ct);
}
```

Keep the method under 50 lines by splitting out private helpers, for example `ReadSearchBudgetAsync`, `LoadPlannerFormatsAsync` and `ExecuteSearchAsync`.

**Setup:**

1. Read `now` once from `timeProvider`. Set `day = QuotaDay.For(now)`, `src = source.Source`, and `publishedAfter = now - TimeSpan.FromDays(Discovery.PublishedWithinDays)`.
2. **Budget.** Read the `QuotaLedgerEntry` rows for (`QuotaDay == day`, `Bucket == Search`, `Source == src`).
   - Spend is the sum of `Units` over every outcome, including Reserved and Failed.
   - If any of those rows has `Outcome == QuotaExceeded`, the budget is 0. Otherwise it is `max(0, Quota.SearchDailyCalls - spend)`.
   - This is a planning estimate only. The quota guard inside the metered source still enforces the real ceiling.
3. Load the active formats (`IsActive`) with `AsNoTracking`.
4. Count enrolled channels per `StratumFormatId`, where `Status == Enrolled` and `Source == src`.
5. Compute `LastRunAt` per format as the maximum `RanAt` over `DiscoveryRun` rows where `Source == src`.
6. Build the `PlannerFormat` list, call `DiscoveryPlanner.Plan(formats, Enrolment.StratumTarget, budget, day.DayNumber)`, and execute the entries in order.

**Page tokens.** Keep a dictionary keyed by `(FormatId, Query)` that holds the last `NextPageToken`, or a marker that the query is exhausted.

- `PageIndex == 0` searches with a null token.
- `PageIndex > 0` uses the saved token. If there is no saved token (null, exhausted, or never searched), skip the entry without a call.
- Tokens are therefore followed only in extra rounds.

**Per call:**

- Read `ranAt = timeProvider.GetUtcNow()` before the call, then call `SearchVideosAsync(new SearchRequest(query, publishedAfter, token), ct)`.
- **On failure**, switch on `PublicChannelErrorCodes.CodeOf(result)`:
  - `QuotaRefused`, `QuotaExceeded`, `RateLimited` or `NotApproved`: log and stop the step, writing no run. The step returns normally. Later steps still run, because enrolment spends from the Shared bucket, not the Search bucket.
  - `Upstream` or `NotFound`: log, write no run, mark the `(FormatId, Query)` key exhausted, and continue with the next entry.
- **On success:**
  - Build one `DiscoveryRun` with `FormatDefinitionId`, `Query`, `PublishedAfter = publishedAfter`, `RanAt = ranAt`, `ResultCount = hits.Count` and `Source = src`.
  - Build its `DiscoveryHit` rows: `Rank` 1..n in returned order, `FoundAt = ranAt`, `Source = src`. Record every hit, even for known channels.
  - Save the page's `NextPageToken` in the token map, or mark the key exhausted when it is null.
  - Take the distinct channel IDs in page order and query `CohortChannels` for those that already exist, with no filter on `Source`, because the unique index spans all sources. Each ID not already present becomes a `CohortChannel` with:
    - `ChannelId`;
    - `Status = Candidate`;
    - `StratumFormatId` = this entry's format;
    - `FirstFoundAt = ranAt`;
    - `Source = src`;
    - `EvaluationCount = 0`;
    - `NextEvaluationAt` and `LastConfirmedAt` left null.
  - Never update an existing channel.
- **Save once per call** with `SaveChangesAsync`, then call `db.ChangeTracker.Clear()`.
  - On a non-cancellation exception during the save, log it, call `ChangeTracker.Clear()`, and continue with the next entry. Clearing stops a failed call's entities from riding along with the next save.
  - Saving per call means the explicit existence check sees channels created earlier in the same pass. The first format in plan order wins a shared channel.
  - This explicit check is required: Postgres would reject a duplicate through the unique index, but InMemory would not.
  - A query over 500 characters (possible only through an owner edit) fails at save and takes this same path.
- Cancellation (`OperationCanceledException`) is never caught. It propagates.

### 5. `FormatPredictorCollectorService.cs`

```csharp
public sealed class FormatPredictorCollectorService(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider,
    ILogger<FormatPredictorCollectorService> logger) : BackgroundService
{
    internal static readonly TimeSpan TickInterval = TimeSpan.FromHours(1);

    // Loop: RunPassAsync first (startup), then Task.Delay(TickInterval, timeProvider, stoppingToken), repeat.
    protected override Task ExecuteAsync(CancellationToken stoppingToken);

    internal Task<CollectorPassOutcome> RunPassAsync(CancellationToken ct);
}
```

- **Day marker.** Keep a private in-memory `DateOnly? _lastRunQuotaDay`. No database entity records the last run: a new entity would need a migration and would break section 06's retention coverage test.
- **`RunPassAsync`**, in this exact order:
  1. Read `options.CurrentValue` and the time once, then compute `today = QuotaDay.For(now)`.
  2. If `!Enabled`, return `Disabled` before creating any scope.
  3. If `_lastRunQuotaDay == today`, return `AlreadyRanToday`.
  4. Create a scope and call `IRetentionHealth.CheckAsync(ct)`. If the verdict is unhealthy, log a warning that includes the code `PublicChannelErrorCodes.RetentionUnhealthy` and the verdict's `Reason`, then return `RetentionUnhealthy`.
  5. Only after the health check passes, resolve `IEnumerable<ICollectorStep>` from the scope. This is the point where the data source, the fixture world and the meter are first built.
  6. Run each step in turn inside its own `try`/`catch (Exception ex) when (ex is not OperationCanceledException)`. On an exception, log it with the step's `Name` and continue with the next step.
  7. Set `_lastRunQuotaDay = today` and return `Ran`.
- **Retries.** Disabled and unhealthy passes do not mark the day, so the next hourly tick tries again. This covers the startup race, where the collector's first tick can come before retention's first pass has completed.
- **Restarts.** A restart loses the marker, so a second pass can run on the same quota day. That pass is bounded: discovery plans only the remaining search spend, and the quota guard enforces the ceilings.
- **`ExecuteAsync`.** Wrap each `RunPassAsync` call in a non-cancellation catch that logs, so a thrown pass (for example the health query failing) never ends the loop. A thrown pass does not mark the day. Use `Task.Delay(TickInterval, timeProvider, stoppingToken)`, never `DateTimeOffset.Now`.
- **No data source in the constructor.** The collector never injects `IPublicChannelDataSource`. The collector is a singleton, the data source is scoped, and `CollectorDependencyTests` enforces this.
- With `Enabled = false` (the default), each tick returns before creating a scope. Existing host and `WebApplicationFactory` tests are therefore unaffected. Confirm this at the section gate.

### 6. Registration and the fixture world

Edit `AddFormatPredictorDependencies` in `src/PBA.Infrastructure/DependencyInjection.cs` (created by section 05).

**Replace** section 05's `SyntheticWorld` singleton with one built from the format seed:

```csharp
services.AddSingleton(sp =>
{
    // seedQueries: IFormatDefinitionSource.Load() flattened over SearchQueries,
    // Distinct(StringComparer.OrdinalIgnoreCase), because fixture matching is case-insensitive.
    return SyntheticWorld.Generate(new SyntheticWorldSpec
    {
        Seed = PublicChannelDataSourceFactory.FixtureWorldSeed,
        Anchor = sp.GetRequiredService<TimeProvider>().GetUtcNow(),
        Queries = seedQueries,
        ChannelCount = 10 * seedQueries.Count,
    });
});
```

- Ten channels per distinct query lets every stratum find candidates in fixture mode.
- Queries the owner later edits in the database won't match any fixture channel, so they return zero hits. That is acceptable for a development-only fixture.

**Add:**

```csharp
services.AddScoped<ICollectorStep, DiscoveryStep>();
services.AddHostedService<FormatPredictorCollectorService>();
```

Do not register `TimeProvider`, `ApplicationDbContext`, `IFormatDefinitionSource` or `IRetentionHealth` again. They already exist.

## Notes for later sections

- **Section 09:**
  - Treat `Candidate` as always due for evaluation (its `NextEvaluationAt` is null).
  - All candidates created by one call share the same `FirstFoundAt`, so the first-come-first-served order needs a deterministic tie-break, for example `ChannelId` ordinal.
  - Register `EnrolmentEvaluator` as the second `ICollectorStep` and add it to the expected set in `Collector_IsOnlyHostedServiceDependingOnDataSource`.
  - Re-point `Collector_Enabled_RunsDiscoveryThenEnrolment` to the real evaluator.
- **Section 10:** the status endpoint can reuse the ledger-spend read and the `RetentionHealthVerdict`.
- **Re-finding after 29 days:** an unapproved channel deleted by retention at 29 days can be found again later as a new Candidate. This is inherent to the retention policy and is not solved here.

## Out of scope

- `EnrolmentEvaluator` and the enrolment rules (section 09).
- The status endpoint (section 10).
- Relevance-ordered discovery, which was deliberately not built.

## Files

**Create** (in `src/PBA.Infrastructure/Services/FormatPredictor/`):

- `ICollectorStep.cs`
- `CollectorPassOutcome.cs`
- `FormatPredictorCollectorService.cs`
- `DiscoveryPlanner.cs`
- `PlannerFormat.cs`
- `PlannedSearch.cs`
- `DiscoveryStep.cs`

**Modify:**

- `src/PBA.Infrastructure/DependencyInjection.cs`: in `AddFormatPredictorDependencies`, the fixture-world line, the step registration and the hosted-service registration.

**Create tests** (in `tests/PBA.Infrastructure.Tests/FormatPredictor/`):

- `DiscoveryPlannerTests.cs`
- `DiscoveryStepTests.cs`
- `FormatPredictorCollectorServiceTests.cs`
- `CollectorDependencyTests.cs`

**Modify tests:**

- `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorCompositionTests.cs`: add `Composition_FixtureWorld_QueriesComeFromFormatSeed`.

## Done when

- Every test listed above exists with its exact name and passes.
- `dotnet build` succeeds with no new warnings, and the full backend suite (`dotnet test`) is green, including the existing host and `WebApplicationFactory` tests with the collector registered and `Enabled = false`.
- `Collector_IsOnlyHostedServiceDependingOnDataSource` passes, its non-vacuity check flags the sample service, and its BASIS limit is written in the test's doc comment.
- In a development run with `Enabled = true` and `Source = Fixture`, after the retention service has completed a pass, one collector pass writes `DiscoveryRun`, `DiscoveryHit` and Candidate `CohortChannel` rows. The `Search` ledger rows for that quota day do not exceed `SearchDailyCalls`.
- No method exceeds 50 lines, and no file exceeds 400 lines.
