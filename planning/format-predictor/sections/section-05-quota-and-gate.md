# Section 05: Quota guard, quota meter, approval gate and composition

## What this section delivers

The Format Predictor follows a fair sample of brand-new, small YouTube channels to estimate each content format's odds of reaching 1k, 10k or 100k views. Every byte of other channels' public data comes through one seam, `IPublicChannelDataSource` (built in section 04). This section adds the safety layers around that seam and the single DI registration that assembles them:

1. **`QuotaDay`**: maps an instant to its Google quota day, which is the `America/Los_Angeles` calendar date.
2. **`IQuotaGuard` / `QuotaGuard`**: a singleton that reserves quota in a persisted ledger (`QuotaLedgerEntry`). It writes through its **own** short-lived `DbContext`, and it serialises reservations with a `SemaphoreSlim`.
3. **`MeteredPublicChannelDataSource`**: a wrapper that reserves each call's cost before calling the inner source, then records how the call ended.
4. **`ApprovalGatedPublicChannelDataSource`**: a wrapper for live sources only. It refuses every call with `NotApproved`, and never calls the inner source, unless the feature is enabled **and** YouTube approval is recorded with a reference.
5. **`PublicChannelDataSourceFactory`**: the only way an `IPublicChannelDataSource` is built. It reads `FormatPredictor:Source`.
6. **`AddFormatPredictorDependencies`**: the DI extension for the feature. It takes over the options registration from section 03.
7. Composition and architecture tests. Together they prove that no unwrapped live source can be resolved and that no FormatPredictor type can reach YouTube by another path.

**Out of scope here** (named only so you don't build them):
- `RetentionHealth` and its two tests (`RetentionHealth_NoRunYet_Unhealthy`, `RetentionHealth_StaleOrFailedLastRun_CollectorRefuses`). These belong to section 06, even though the test plan lists them next to the quota tests.
- The collector's "can't delete, don't collect" check, which returns `RetentionUnhealthy`. That is section 08.
- The fixture-source and `SyntheticWorld` tests (section 04).
- The live YouTube client (slice 6).

## Background you need

**Why the gates exist.** YouTube's data rules say other channels' data may be kept for at most 30 days, and new metrics may not be built from it, unless YouTube approves PBA as an audited analytics client. Until then the feature runs only on obviously fake `FIXTURE_` data. Two config gates default to off: `FormatPredictor:Enabled` and `FormatPredictor:DerivedMetricsApproved`. While approval is off, the way services are composed must make a live call impossible, and a test must prove it.

**Why a quota ledger.** The YouTube Data API project has a 10,000-unit shared daily bucket, a separate `search.list` bucket of 100 calls a day, and a `videos.batchGetStats` bucket of 10,000 calls a day (used from slice 3). PBA's publishing and the analytics poller spend from the same project. The predictor makes thousands of small calls, so it meters **only its own calls against its own ceilings**. It never claims to know the project's total spend. The existing upload pacer deliberately avoids a ledger because it can derive spend from bookings it already stores. The predictor has no bookings, so it needs one.

**Default ceilings** (from section 03's `FormatPredictorQuotaOptions`):

| Setting | Default | Google limit setting |
| --- | --- | --- |
| `SharedDailyUnits` | 4000 | `SharedGoogleLimit` = 10000 |
| `SearchDailyCalls` | 90 | `SearchGoogleLimit` = 100 |
| `BatchGetStatsDailyCalls` | 5000 | `BatchGetStatsGoogleLimit` = 10000 |

**Quota day.** Google resets quota at Pacific midnight, so the ledger uses the IANA zone `America/Los_Angeles` through `TimeZoneInfo`. That covers both UTC-7 in summer and UTC-8 in winter. The upload pacer's fixed UTC-8 is **deliberately not copied**: the pacer wants to roll the day over late, while the ledger wants to be accurate. Google's own `quotaExceeded` error remains the backstop. The zone ID has a single definition, `FormatPredictorQuotaOptions.QuotaTimeZoneId` (section 03). Section 03's validator already fails startup on a host where the zone can't be resolved.

**Error-code convention (section 04).** `PBA.Domain.Common.Result` has no code field. A failure from any `IPublicChannelDataSource` implementation or wrapper carries its code as **`Errors[0]`**, with an optional detail in `Errors[1]`. Build failures with `PublicChannelErrorCodes.Failure<T>(code, detail)` and read codes with `PublicChannelErrorCodes.CodeOf(result)`. Branch on the code, never on `FailureType` or on message text. The codes are `QuotaExceeded`, `RateLimited`, `NotApproved`, `QuotaRefused`, `RetentionUnhealthy`, `NotFound` and `Upstream`.

**The seam (section 04), repeated so this section stands alone:**

```csharp
public interface IPublicChannelDataSource
{
    DataSource Source { get; }
    Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct);           // Search bucket
    Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct); // <= 50, Shared
    Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct); // Shared
}
```

**Ledger entity (section 01) and enums:**

```csharp
class QuotaLedgerEntry {
    Guid Id; DateOnly QuotaDay;          // America/Los_Angeles calendar day
    QuotaBucket Bucket;                  // Shared = 0 | Search = 1 | BatchGetStats = 2
    required string Method; int Units; DataSource Source;   // DataSource: Unknown = 0 | Fixture = 1 | YouTubeApi = 2
    QuotaCallOutcome Outcome;            // settable. Reserved = 0 | Succeeded = 1 | Failed = 2 | QuotaExceeded = 3
    DateTimeOffset At;
}
```

Section 02 maps it to the `QuotaLedgerEntries` table, with an index on `(QuotaDay, Bucket, Source)` for the guard's spend query. It also exposes `DbSet<QuotaLedgerEntry> QuotaLedgerEntries` on `ApplicationDbContext` and `IAppDbContext`.

**Ground rules:**
- Warnings are errors.
- Tests are named `Method_Scenario_Result` and use xUnit 2.9.3 and Moq.
- New code takes `TimeProvider`. No test reads the wall clock, and no test makes a network call.
- Don't change publishing, OAuth or existing analytics code.
- No deploys, no applied production migrations, no flag flips.
- `PBA.Infrastructure` already has `InternalsVisibleTo("PBA.Infrastructure.Tests")`, so `internal` members are visible to tests.

## Dependencies

- **Section 01:** `QuotaLedgerEntry`, `QuotaBucket`, `QuotaCallOutcome`, `DataSource`.
- **Section 02:** the `QuotaLedgerEntries` table and the **`IDbContextFactory<ApplicationDbContext>` registration**.
  - Section 02 registers the factory inside `AddInfrastructureDependencies`, next to `AddDbContext`, because the shared Npgsql data source exists only there.
  - The plan's file list says `AddFormatPredictorDependencies` includes `AddDbContextFactory`. Section 02's later, more specific decision wins: **this section does not register the factory again.**
- **Section 03:**
  - `FormatPredictorOptions` (`Enabled`, `DerivedMetricsApproved`, `ApprovalReference`, `Source`, `Quota`);
  - `FormatPredictorQuotaOptions` (the ceilings and `QuotaTimeZoneId`);
  - the `FormatPredictorSource` enum (`Fixture = 1`, `YouTubeApi = 2`);
  - the `AddFormatPredictorOptions(IServiceCollection, IConfiguration)` extension, which binds with `ValidateOnStart` and registers the validator.

  Section 03 also wired `services.AddFormatPredictorOptions(configuration)` directly into `AddInfrastructureDependencies`, and handed it over to this section (see "Registration").
- **Section 04:**
  - `IPublicChannelDataSource`, the records and `PublicChannelErrorCodes`;
  - `SyntheticWorld`, `SyntheticWorldSpec` and `FixturePublicChannelDataSource(SyntheticWorld world, TimeProvider timeProvider)`.
- **Blocks section 06**, which reuses the test clock and InMemory helpers created here. **Blocks section 08**, whose collector resolves `IPublicChannelDataSource` through this composition. Section 09's evaluator branches on `QuotaRefused`, `QuotaExceeded` and `RateLimited`, exactly as produced here.

---

## Tests first

All files are in `tests/PBA.Infrastructure.Tests/FormatPredictor/`. Write each test, watch it fail, then implement.

### Shared test helpers (create these first)

- **`TestClock.cs`**: `internal sealed class TestClock(DateTimeOffset start) : TimeProvider`, with `GetUtcNow()`, `void SetUtcNow(DateTimeOffset)` and `void Advance(TimeSpan)`.
  - The existing `tests/PBA.Infrastructure.Tests/Publishing/FixedClock.cs` is immutable and belongs to the publishing tests. Leave it unchanged.
  - Section 06 reuses `TestClock`.
- **`InMemoryContextFactory.cs`**: `internal sealed class InMemoryContextFactory : IDbContextFactory<ApplicationDbContext>`.
  - It holds one `InMemoryDatabaseRoot` and a unique database name (built once in the helper; `Guid.NewGuid()` is fine in test code).
  - `CreateDbContext()` returns `new ApplicationDbContext(options)` built with `UseInMemoryDatabase(name, root)`.
  - Sharing the explicit `InMemoryDatabaseRoot` guarantees that the guard's context and the asserting context see one store. Same-name sharing without a root usually works, but don't rely on it.
  - Tests assert the ledger **only through a separate context** created from this factory, never through the guard's context.
- **`ScriptedPublicChannelDataSource.cs`**: a hand-written fake `IPublicChannelDataSource`.
  - `Source` is settable through the constructor.
  - Each method returns a scripted `Result` (a queue or a delegate per method) and increments a per-method call counter.
  - An optional `Func<Task>` hook runs **during** the call, before returning; `Reserve_CommitsLedgerRowBeforeInnerCall` uses it.
  - It can also be scripted to throw.
- **Options helper:** a small `IOptionsMonitor<FormatPredictorOptions>` test double, or `Mock<IOptionsMonitor<...>>` with `CurrentValue` set up. Build options with object initialisers, for example `new FormatPredictorOptions { Quota = new FormatPredictorQuotaOptions { SearchDailyCalls = 3 } }`.

### `QuotaDayTests.cs`

- **`QuotaDay_LosAngelesZoneResolves`**. `QuotaDay.For(instant)` returns the Pacific calendar date on either side of both offsets:
  - `2026-07-16T06:59:00Z` gives 2026-07-15, and `2026-07-16T07:00:00Z` gives 2026-07-16 (PDT, UTC-7);
  - `2026-01-16T07:59:00Z` gives 2026-01-15, and `2026-01-16T08:00:00Z` gives 2026-01-16 (PST, UTC-8).

  This runs on the dev machine. Section 03's startup validation covers the container.

### `QuotaGuardTests.cs` (the guard used directly)

- **`Reserve_UsedPlusCostEqualsCeiling_Allowed`**. Shared ceiling 5. Seed ledger rows totalling 4 units for today, `Shared`, `Fixture`. Reserving 1 unit succeeds, and a fresh context sees 5 units across the rows.
- **`Reserve_UsedPlusCostExceedsCeiling_RefusedAndNothingWritten`**. Seed 5 units against a ceiling of 5. Reserving 1 fails with code `QuotaRefused`, and the ledger row count is unchanged.
  - The "inner not called" half is asserted in the metered tests below.
- **`ReservedAndFailedRows_CountTowardCeiling`**. Seed one `Reserved` row and one `Failed` row (with `Succeeded` filling the rest) up to the ceiling. The next reservation is refused with `QuotaRefused`. Every outcome consumes the ceiling.
- **`ClosedBucket_SurvivesRestart`**. Seed a persisted `QuotaExceeded` row for (today, `Search`, `Fixture`). A **new** `QuotaGuard` instance over the same factory refuses a `Search` reservation with code `QuotaExceeded`.
- **`ClosedBucket_ReopensAtPacificMidnight_SummerAndWinter`**. A `[Theory]` with two cases:
  - July: the clock is at `2026-07-15T23:59-07:00`, converted to UTC;
  - January: the clock is at `2026-01-15T23:59-08:00`, converted to UTC.

  Steps:
  1. Close the `Search` bucket by seeding a `QuotaExceeded` row for that quota day.
  2. Assert that a reservation is refused.
  3. `Advance` one minute.
  4. Assert that a reservation succeeds, and that the new row's `QuotaDay` is the next date.
  5. Assert that spend for the new day is just that row, so yesterday's rows don't count.
- **`FixtureSpend_DoesNotCountAgainstLiveBudget`**. Fill the `Shared` ceiling with `Fixture` rows. A reservation with `DataSource.YouTubeApi` is allowed. The guard API takes the source explicitly, so this test calls the guard directly.
- **`ConcurrentReservations_NeverExceedCeiling`**. Ceiling N = 20. Start 100 reservations of 1 unit in parallel (`Task.Run` and `Task.WhenAll`) on one guard. Exactly 20 succeed, 80 fail with `QuotaRefused`, and the ledger has exactly 20 rows. The InMemory provider has no transactions, so this proves the semaphore, which is the point.
- Reject `Reserved` as an outcome: `CompleteAsync(id, QuotaCallOutcome.Reserved, ...)` throws `ArgumentException`. Fold this into one of the tests above, or add `Complete_ReservedOutcome_Throws`.

### `MeteredPublicChannelDataSourceTests.cs` (meter over a real `QuotaGuard`, InMemory, `TestClock`, scripted inner)

- **`Reserve_CommitsLedgerRowBeforeInnerCall`**. The scripted inner's during-call hook opens its **own** context from the shared factory and finds exactly one `Reserved` row for the method being called. Capture the result and assert it after the call. Afterwards, the row is `Succeeded`.
- **`Reserve_UsedPlusCostExceedsCeiling_RefusedAndNothingWritten`** (meter half; you may name it `Metered_CeilingReached_InnerNotCalled`). With the search ceiling full, `SearchVideosAsync` returns `QuotaRefused`, the inner's search counter is 0, and the row count is unchanged.
- **`SuccessfulCall_RowMarkedSucceeded`**. Each of the three methods, given a successful inner, leaves one row with `Succeeded`. The rows have the right bucket, method name, units and `Source`, where the source is the inner's `Source`.
- **`UpstreamError_RowMarkedFailed`**. The inner returns `Upstream`, and in a second case `NotFound`. The row is `Failed`, and the inner's failure is returned unchanged, so `CodeOf` still gives the inner's code.
- **`QuotaExceeded_ClosesOnlyThatBucket_ForRestOfDay`**. The inner returns `QuotaExceeded` on search.
  - The row is marked `QuotaExceeded`.
  - Later `SearchVideosAsync` calls return `QuotaExceeded` **without calling the inner**, so the counter stays at 1.
  - A `GetChannelsAsync` call, in the `Shared` bucket, still reaches the inner and succeeds.
- **`RateLimited_DoesNotCloseBucket`**. The inner returns `RateLimited` once and then succeeds. The first call returns `RateLimited`, and its row is `Failed`, not `QuotaExceeded`. The next call reaches the inner.
- **`InnerThrows_RowMarkedFailedAndRethrown`** (added by this section; it pins the exception decision below). The inner throws `HttpRequestException`. The same exception propagates out of the meter, and the row is `Failed`. Add a second case where the inner throws `OperationCanceledException` because the caller's token was cancelled: the row is still `Failed`, because the completion write uses `CancellationToken.None`.
- **`CallerFailure_DoesNotLoseLedgerRows`**.
  1. Create a "caller" `ApplicationDbContext` over the same InMemory store, with a `SaveChangesInterceptor` that throws.
  2. Stage some unrelated entity in it.
  3. Make a metered call, which writes ledger rows through the guard's own context.
  4. Call the caller's `SaveChangesAsync` and assert that it throws.
  5. Call `ChangeTracker.Clear()` on the caller's context.

  Then a fresh context still finds the ledger rows. This proves the guard can never flush or lose the caller's work, and that the caller's failure can never lose ledger rows.

### `ApprovalGateTests.cs` (strict `Mock<IPublicChannelDataSource>(MockBehavior.Strict)` as inner)

- **`Gate_NotApproved_EveryInterfaceMethodMakesZeroInnerCalls`**. This is the class-level test: a method added to the interface in slice 3 is covered automatically.
  - Take `typeof(IPublicChannelDataSource).GetMethods()` and **exclude `IsSpecialName` methods**, which drops the `Source` getter. `Source` is metadata about the wrapped source, not a data call.
  - Assert the filtered list is non-empty.
  - Invoke each method on the gate (options: `Enabled = true`, `DerivedMetricsApproved = false`) with default arguments: `CancellationToken.None` for tokens and `null` for everything else.
  - Await each result as `Task` and read its `Result` property as a `PBA.Domain.Common.Result`. `Result<T>` derives from `Result`.
  - Assert `PublicChannelErrorCodes.CodeOf(r) == NotApproved` for each, and `inner.Invocations` is empty.
- **`Gate_EnabledFalse_ZeroInnerCalls`**: approved, with a reference, but `Enabled = false`. Every data method returns `NotApproved` and the inner is never invoked. You may reuse the reflection loop as a private helper.
- **`Gate_ApprovedWithoutReference_ZeroInnerCalls`**: enabled and approved, with `ApprovalReference` of `null`, `""` and `"   "` as a `[Theory]`. All return `NotApproved` with zero inner calls. (The startup validator also rejects this configuration. The gate doesn't trust that.)
- **`Gate_AllConditionsMet_PassesThrough`**: enabled, approved, with a reference such as `"2027-03-01 ticket 12345"`. The inner is set up to return a specific `Result` instance for each method, and the gate returns **the same instance** (`Assert.Same`).

### `FormatPredictorCompositionTests.cs`

- **`Composition_FixtureSource_ResolvesMeteredFixture`**. Build a `ServiceCollection` with:
  - `AddLogging()`;
  - `AddSingleton<TimeProvider>(new TestClock(...))`;
  - `AddSingleton<IHostEnvironment>` with `EnvironmentName = "Development"`. This is needed because the first read of `IOptionsMonitor.CurrentValue` runs section 03's validator, which takes the environment;
  - `AddSingleton<IDbContextFactory<ApplicationDbContext>>(new InMemoryContextFactory())`;
  - an empty in-memory `IConfiguration`, so the defaults apply;
  - `AddFormatPredictorDependencies(configuration)`.

  Build the provider with `ValidateScopes = true`. Resolve `IPublicChannelDataSource` from a scope. Assert:
  - it is a `MeteredPublicChannelDataSource`, and its `internal Inner` is a `FixturePublicChannelDataSource`;
  - `Source` is `DataSource.Fixture`;
  - a smoke `GetChannelsAsync([])` succeeds and writes one `Succeeded` `Shared` row with `Source = Fixture`.
- **`Composition_NoUnwrappedLiveSourceRegistered`**. Build a `ServiceCollection` and call the real **`AddInfrastructureDependencies`** with an in-memory configuration holding a dummy `ConnectionStrings:DefaultConnection`, as section 02's factory test does. Nothing connects. Scanning the whole infrastructure collection catches a stray registration anywhere, not just in the predictor's own method. Assert:
  - there is exactly one descriptor whose `ServiceType == typeof(IPublicChannelDataSource)`. It is `Scoped`, has a non-null `ImplementationFactory`, and a null `ImplementationType` and `ImplementationInstance`;
  - no descriptor of **any** service type has an `ImplementationType` (or a non-null `ImplementationInstance` whose type) that implements `IPublicChannelDataSource`;
  - there is exactly one `IValidateOptions<FormatPredictorOptions>` descriptor, which proves the handover from section 03 left a single options registration;
  - there is exactly one `IQuotaGuard` descriptor, and it is a `Singleton`.

### `FormatPredictorArchitectureTests.cs`

- **`Architecture_FormatPredictorNeverReferencesOAuthClientOrGoogleSdk`**.
  - **Types inspected:**
    - every type, including nested and compiler-generated types such as async state machines and closures, in the `PBA.Infrastructure` and `PBA.Application` assemblies whose namespace starts with `PBA.Infrastructure.Services.FormatPredictor` or `PBA.Application.Features.FormatPredictor`;
    - every type in `PBA.Domain.Entities.FormatPredictor`;
    - an **explicit list** of seam types that live in a shared namespace: `IPublicChannelDataSource`, `IQuotaGuard`, `PublicChannelErrorCodes`, the six records in `PublicChannelRecords.cs`, `FormatPredictorOptions`, the four nested `FormatPredictor*Options` classes and `FormatPredictorOptionsValidator`.
  - **Members inspected** (all instance, static, public and non-public, declared-only): field types, constructor parameter types, property types, and method return and parameter types.
  - **Unwrapping:** unwrap arrays, by-ref types and nullable types, and recurse into generic type arguments. A `Task<Result<IReadOnlyList<X>>>` must still expose `X`.
  - **Forbidden:**
    - `typeof(IYouTubeApiClient)`, which lives in `src/PBA.Application/Common/Interfaces/IYouTubeApiClient.cs`;
    - any type whose assembly name starts with `Google.Apis`. Both `PBA.Application` and `PBA.Infrastructure` reference Google.Apis packages, so this check matters.
  - **Guards against a vacuous pass:**
    - assert that the scan visited more than 10 types;
    - run the same inspector over a private nested sample class in the test file that has an `IYouTubeApiClient` field, and assert that it is flagged. This proves the inspector can fail.

---

## Implementation

### 1. `QuotaDay`: `src/PBA.Infrastructure/Services/FormatPredictor/QuotaDay.cs`

```csharp
/// <summary>Google's quota day: the America/Los_Angeles calendar date of an instant.
/// Uses the IANA zone (UTC-7 in summer, UTC-8 in winter) because the ledger aims to be accurate;
/// the upload pacer's fixed UTC-8 is deliberately not copied (its goal is to roll the day late).</summary>
public static class QuotaDay
{
    public static DateOnly For(DateTimeOffset instant);
}
```

- Resolve the zone once into a `private static readonly TimeZoneInfo` with `TimeZoneInfo.FindSystemTimeZoneById(FormatPredictorQuotaOptions.QuotaTimeZoneId)`. Never repeat the zone string.
- Compute `DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime)`.
- A host without the zone already fails section 03's startup validation, so the static initialiser is never the first place the problem shows.

### 2. `IQuotaGuard`: `src/PBA.Application/Common/Interfaces/IQuotaGuard.cs`

```csharp
public interface IQuotaGuard
{
    /// Reserves `units` in `bucket` for the current quota day and `source`, committing a Reserved
    /// ledger row before returning. Success value: the ledger entry id.
    /// Failure codes (Errors[0]): QuotaExceeded when the bucket is closed for the day,
    /// QuotaRefused when used + units would exceed the ceiling. A refusal writes nothing.
    Task<Result<Guid>> ReserveAsync(QuotaBucket bucket, string method, int units, DataSource source, CancellationToken ct);

    /// Records how the reserved call ended. outcome must be Succeeded, Failed or QuotaExceeded.
    Task CompleteAsync(Guid ledgerEntryId, QuotaCallOutcome outcome, CancellationToken ct);
}
```

The interface lives in Application so that later Application-layer code can depend on the abstraction. Failures use `PublicChannelErrorCodes.Failure<Guid>(code, detail)`, so the `Errors[0]` convention holds here too.

### 3. `QuotaGuard`: `src/PBA.Infrastructure/Services/FormatPredictor/QuotaGuard.cs`

```csharp
public sealed class QuotaGuard(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider) : IQuotaGuard
```

Registered as a **singleton**. All three dependencies are singletons, so `ValidateScopes` and `ValidateOnBuild`, both on by default in Development, are satisfied.

**`ReserveAsync`** holds one `SemaphoreSlim(1, 1)` field for the **check-and-insert only**:

1. `await _gate.WaitAsync(ct)`, inside `try` / `finally` that releases.
2. Read `now` once from `timeProvider`, and compute `day = QuotaDay.For(now)`.
3. `await using var db = contextFactory.CreateDbContext();`. Every call gets its own context, which is never the caller's.
4. **Closed?** If any row for `(day, bucket, source)` has `Outcome == QuotaExceeded`, return a `QuotaExceeded` failure with detail `"bucket {bucket} closed for quota day {day}"`. Write nothing.
5. **Spend:** sum `Units` over **all** rows for `(day, bucket, source)`, whatever their outcome.
6. **Ceiling** from `options.CurrentValue.Quota`, read on every call:
   - `Shared` uses `SharedDailyUnits`;
   - `Search` uses `SearchDailyCalls`;
   - `BatchGetStats` uses `BatchGetStatsDailyCalls`.

   Use an exhaustive switch with a throwing discard arm, because warnings are errors and CS8524 applies.
7. If `used + units > ceiling`, return a `QuotaRefused` failure with the numbers in the detail. Write nothing.
8. Otherwise add a `QuotaLedgerEntry` with:
   - `Id = Guid.NewGuid()`, `QuotaDay = day`, `Bucket`, `Method`, `Units`, `Source`;
   - `Outcome = Reserved`, `At = now`.

   Then `SaveChangesAsync(ct)` and return the ID.

The semaphore is **never held across the upstream call**. Holding it there would serialise every YouTube call.

**`CompleteAsync`**: reject `Reserved` with `ArgumentException`. Then open a fresh context, load the row by ID, set `Outcome`, and save. No semaphore is needed: it updates one row and doesn't change spend. If the row is missing (only possible if retention deleted it, after 400 days), do nothing.

**Accounting rules (exact; put them in the class doc comment):**
- Every ledger row counts toward the ceiling, whatever its outcome:
  - `Reserved` counts, because a crash between the call and the update leaves one behind;
  - `Failed` counts, because Google charges invalid requests at least one point.
- A refused reservation writes nothing.
- A reservation is allowed when `used + cost <= ceiling`.
- A bucket is closed for the rest of its quota day when a **persisted** `QuotaExceeded` row exists for (day, bucket, source). Closure therefore survives a restart.
- Spend is filtered by `Source`, so fixture spend never counts against the live budget.

**Concurrency note (required in the doc comment):** the semaphore serialises reservations within this process only. A second machine running with the flags on and the same API key is a second collector on the same Google project, and this ledger can't see it.

**Disposal:** the semaphore is never exposed as a wait handle, so it needs no disposal. If an analyzer such as CA1001 flags the field under warnings-as-errors, implement `IDisposable` on the guard and dispose the semaphore. Don't suppress the warning.

### 4. `MeteredPublicChannelDataSource`: `src/PBA.Infrastructure/Services/FormatPredictor/MeteredPublicChannelDataSource.cs`

```csharp
public sealed class MeteredPublicChannelDataSource(
    IPublicChannelDataSource inner,
    IQuotaGuard guard,
    ILogger<MeteredPublicChannelDataSource> logger) : IPublicChannelDataSource
{
    internal IPublicChannelDataSource Inner { get; }       // for the composition test
    public DataSource Source => inner.Source;
    // three interface methods, each delegating to one private generic helper:
    // private async Task<Result<T>> MeterAsync<T>(QuotaBucket bucket, string method, int units,
    //     Func<CancellationToken, Task<Result<T>>> call, CancellationToken ct)
}
```

**Cost table:**

| Method | Bucket | Units | Ledger `Method` |
| --- | --- | --- | --- |
| `SearchVideosAsync` | `Search` | 1 (call) | `"search.list"` |
| `GetChannelsAsync` | `Shared` | 1 | `"channels.list"` |
| `GetUploadsPageAsync` | `Shared` | 1 | `"playlistItems.list"` |

Keep the costs as named private constants.

**Flow** of the helper:

1. `ReserveAsync(bucket, method, units, inner.Source, ct)`.
   - On failure, return the failure re-typed as `Result<T>` with the **same code and detail**. That is `QuotaRefused` or `QuotaExceeded`; section 09 branches on both.
   - Don't call the inner.
   - If the reservation itself throws (for example, the database is down), let it propagate. The inner is not called.
2. Call the inner inside `try`.
3. **Map the outcome**, then call `CompleteAsync(id, outcome, CancellationToken.None)`:

| Inner result | Ledger outcome | Returned to caller |
| --- | --- | --- |
| success | `Succeeded` | the inner result |
| `QuotaExceeded` (Google's `quotaExceeded`) | `QuotaExceeded`: closes **only this bucket** for the rest of the quota day. Log a warning naming the bucket. | the inner result |
| `RateLimited` (`rateLimitExceeded` / `userRateLimitExceeded`) | `Failed`: the bucket stays open, and the caller stops for this run | the inner result |
| `NotFound`, `Upstream` or any other failure | `Failed` | the inner result |
| inner **throws**, including `OperationCanceledException` | `Failed`, then `throw;` to rethrow the original | the exception |

- `CancellationToken.None` on the completion write makes sure a cancelled call still leaves a terminal row. Either way the row counts toward the ceiling.
- If `CompleteAsync` itself throws, let it propagate. The row stays `Reserved`, which still counts, so accounting stays conservative. Don't swallow it.
- Never alter the inner's `Result`. The meter is transparent except for refusals.

### 5. `ApprovalGatedPublicChannelDataSource`: `src/PBA.Infrastructure/Services/FormatPredictor/ApprovalGatedPublicChannelDataSource.cs`

```csharp
public sealed class ApprovalGatedPublicChannelDataSource(
    IPublicChannelDataSource inner,
    IOptionsMonitor<FormatPredictorOptions> options) : IPublicChannelDataSource
{
    public DataSource Source => inner.Source;   // metadata, not a data call
    // each data method: if (!IsApproved(options.CurrentValue)) return Failure<T>(NotApproved, ...); else return inner.X(...)
}
```

- It wraps **live sources only**, from slice 6. The fixture graph doesn't use it. It is built and tested now so that the live graph is a one-line change later.
- **`IsApproved`** requires all three conditions:
  - `Enabled`;
  - `DerivedMetricsApproved`;
  - `!string.IsNullOrWhiteSpace(ApprovalReference)`.
- Read `CurrentValue` on every call, never cached. In prod, settings come from compose environment variables that don't reload, so a restart is the real switch. Don't claim otherwise in comments.
- **The approval check is the first statement of every data method**, before any argument use or validation. The reflection test passes `null` arguments and must get `NotApproved`, not an exception.
- On pass-through, return the inner's task result unchanged, the same instance.
- The detail text names which condition failed (feature disabled, not approved, or no approval reference), so the status endpoint and the logs can explain the refusal.

### 6. `PublicChannelDataSourceFactory`: `src/PBA.Infrastructure/Services/FormatPredictor/PublicChannelDataSourceFactory.cs`

```csharp
internal static class PublicChannelDataSourceFactory
{
    /// Fixed seed for the fixture world used by a running app (not by tests, which build their own).
    public const int FixtureWorldSeed = 20261222;

    /// The ONLY construction path for IPublicChannelDataSource. Fixture: Metered(Fixture).
    /// Live (slice 6): Gated(Metered(YouTube)) — the gate sits outside so an unapproved call reserves nothing.
    public static IPublicChannelDataSource Create(IServiceProvider sp);
}
```

- Switch on `sp.GetRequiredService<IOptionsMonitor<FormatPredictorOptions>>().CurrentValue.Source`:
  - **`Fixture`** returns `new MeteredPublicChannelDataSource(new FixturePublicChannelDataSource(sp.GetRequiredService<SyntheticWorld>(), sp.GetRequiredService<TimeProvider>()), sp.GetRequiredService<IQuotaGuard>(), logger)`.
  - **`YouTubeApi`** throws `InvalidOperationException("The live YouTube source is not available before slice 6.")`. This is a deliberate decision, not a gap. Section 03's validator already rejects this value at startup, so the branch is unreachable. Slice 6 replaces the throw with `Gated(Metered(live))`.
  - **Discard arm** throws `InvalidOperationException` naming the unknown value.
- No live implementation is ever registered on its own, wrapped or not. The factory constructs wrappers with `new`, so there is nothing unwrapped in the container to resolve by mistake.

### 7. Registration: `src/PBA.Infrastructure/DependencyInjection.cs`

Add:

```csharp
/// Registers the Format Predictor: options (validated on start), the singleton quota guard, the
/// fixture world, and the single factory-built IPublicChannelDataSource.
/// Requires IDbContextFactory<ApplicationDbContext> and TimeProvider, both registered by
/// AddInfrastructureDependencies (the factory there, beside AddDbContext; see section 02).
public static IServiceCollection AddFormatPredictorDependencies(
    this IServiceCollection services, IConfiguration configuration)
```

Its body, in order:

1. `services.AddFormatPredictorOptions(configuration);` (section 03).
2. `services.AddSingleton<IQuotaGuard, QuotaGuard>();`
3. `services.AddSingleton(sp => SyntheticWorld.Generate(new SyntheticWorldSpec { Seed = PublicChannelDataSourceFactory.FixtureWorldSeed, Anchor = sp.GetRequiredService<TimeProvider>().GetUtcNow() }));`
   - Every other spec member, including the query list, keeps the spec's defaults.
   - The singleton is built on first resolve, which only happens when `Source = Fixture` and something asks for the data source. The anchor is therefore the first-use time.
   - Section 08, the first real consumer, decides how the world's queries line up with the seeded format queries. This section doesn't.
4. `services.AddScoped<IPublicChannelDataSource>(PublicChannelDataSourceFactory.Create);`
   - Scoped, because the collector (section 08) resolves it once per pass inside a scope, as the existing pollers do, and slice 6's live client will be an HTTP-backed scoped service.

Do **not** register `IDbContextFactory<ApplicationDbContext>` or `TimeProvider` here. Both already exist in `AddInfrastructureDependencies`, and registering them twice is exactly what section 02 warned against.

**Handover from section 03.** In `AddInfrastructureDependencies`, replace the direct `services.AddFormatPredictorOptions(configuration);` line (beside the `ChannelAnalyticsOptions` configuration) with `services.AddFormatPredictorDependencies(configuration);`. That leaves exactly one options and validator registration, which `Composition_NoUnwrappedLiveSourceRegistered` asserts.

Nothing in slice 1 resolves `IPublicChannelDataSource`, so this registration changes no runtime behaviour. Existing tests that build the real host keep passing.

---

## Files

| Action | Path |
| --- | --- |
| Create | `src/PBA.Application/Common/Interfaces/IQuotaGuard.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/QuotaDay.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/QuotaGuard.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/MeteredPublicChannelDataSource.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/ApprovalGatedPublicChannelDataSource.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/PublicChannelDataSourceFactory.cs` |
| Modify | `src/PBA.Infrastructure/DependencyInjection.cs`: add `AddFormatPredictorDependencies`, and swap it in for the direct `AddFormatPredictorOptions` call |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/TestClock.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/InMemoryContextFactory.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/ScriptedPublicChannelDataSource.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/QuotaDayTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/QuotaGuardTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/MeteredPublicChannelDataSourceTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/ApprovalGateTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorCompositionTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorArchitectureTests.cs` |

No migration, no `appsettings.json` change, no compose or `.env` change.

## Done when

- Every test above passes under `dotnet test PBA.slnx`, along with the existing suite, with no warnings, since warnings are errors.
- The reflection gate test covers every data method on the interface without naming them.
- `AddInfrastructureDependencies` contains exactly one `IPublicChannelDataSource` registration, which is factory-built and scoped, and exactly one options validator.
- The API starts locally with the default configuration. This proves the new registrations pass `ValidateScopes` and `ValidateOnBuild` in Development.
- No FormatPredictor type references `IYouTubeApiClient` or any `Google.Apis` type.
