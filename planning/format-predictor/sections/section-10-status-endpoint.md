# Section 10: Format Predictor status query and endpoint

## What this section delivers

This section adds a read-only report on the state of the Format Predictor. The owner uses it at the slice 2 review stop to check discovery and enrolment. Slice 2 has no UI.

- A MediatR query, `GetFormatPredictorStatus`, returning `Result<FormatPredictorStatusDto>`.
- `GET /api/format-predictor/status`, mapped like `ChannelAnalyticsEndpoints`.
- A small Application-layer seam, `IFormatPredictorSettingsReader`, with its record `FormatPredictorSettingsView` and its Infrastructure implementation `FormatPredictorSettingsReader`. The handler cannot read Infrastructure options or `QuotaDay` directly; see "Layering" below.
- A pure `RejectionClassifier`, which turns a rejected channel's latest decision into a named rejection bucket.

The report contains:

1. Both gates (`Enabled` and `DerivedMetricsApproved`), whether an approval reference is set (a bool only, never the value), `ConfirmApprovalRevoked`, and the active source.
2. Today's quota for each bucket, against its ceiling, and whether the bucket is closed for the day.
3. The last completed retention run, including failed tables and any skipped approval-dependent deletes.
4. The collector's health verdict: would it run now, and if not, what blocks it.
5. For each stratum, filtered by the active source: candidates, deferred, enrolled, rejected by rule, and vanished.
6. A label saying every count is PBA's own.

The endpoint never calls the data source, never reserves quota, and writes nothing.

## Background you need

**The feature.** The Format Predictor follows a fair sample of brand-new, small YouTube channels to estimate each content format's odds of success. Slice 2 runs on synthetic `FIXTURE_` data only.

- Each run of the daily collector (section 08) does discovery and then enrolment (section 09).
- **Discovery** finds channels through each format's search queries. Each new channel becomes a `CohortChannel` with `Status = Candidate`. Its `StratumFormatId` is the format whose query found it first, which is its **sampling stratum**.
- **Enrolment** evaluates candidates and due re-checks. It writes an append-only `EnrolmentDecision` and updates `CohortChannel.Status`.

**Entities this section reads** (section 01; all in `PBA.Domain.Entities.FormatPredictor`, all exposed on `IAppDbContext`):

```csharp
class FormatDefinition  { Guid Id; string Key; string Name; bool IsActive; ... }            // DbSet FormatDefinitions
class CohortChannel     { Guid Id; string ChannelId; Guid StratumFormatId; CohortStatus Status;
                          DateTimeOffset FirstFoundAt; ...; DataSource Source; }            // DbSet CohortChannels
class EnrolmentDecision { Guid Id; Guid CohortChannelId; DateTimeOffset DecidedAt; EnrolmentOutcome Outcome;
                          IReadOnlyList<EnrolmentReasonResult> Reasons /* jsonb */; string RulesVersion; DataSource Source; } // DbSet EnrolmentDecisions
class QuotaLedgerEntry  { Guid Id; DateOnly QuotaDay; QuotaBucket Bucket; string Method; int Units;
                          DataSource Source; QuotaCallOutcome Outcome; DateTimeOffset At; }  // DbSet QuotaLedgerEntries
class RetentionRun      { Guid Id; DateTimeOffset StartedAt; DateTimeOffset? CompletedAt; bool ApprovedAtRun;
                          bool ApprovalDependentDeletesSkipped; IReadOnlyDictionary<string,int> DeletedByTable;
                          IReadOnlyList<string> FailedTables; }
```

**Enums** (`PBA.Domain.Enums`):

- `CohortStatus`: `Candidate = 0, Deferred = 1, Enrolled = 2, Rejected = 3, Vanished = 4`.
- `EnrolmentOutcome`: `Enrolled = 0, Rejected = 1, Deferred = 2, Vanished = 3`.
- `EnrolmentRule`: `Subscribers = 0, SubscribersVisible = 1, UploadHistoryAffordable = 2, StratumCapacity = 3, Age = 4, MinimumUploads = 5`.
- `RuleResult`: `Passed = 0, Failed = 1, NotEvaluated = 2`. `EnrolmentReasonResult` is `record (EnrolmentRule Rule, RuleResult Result)`.
- `DataSource`: `Unknown = 0, Fixture = 1, YouTubeApi = 2`.
- `QuotaBucket`: `Shared = 0, Search = 1, BatchGetStats = 2`.
- `QuotaCallOutcome`: `Reserved = 0, Succeeded = 1, Failed = 2, QuotaExceeded = 3`.
- `FormatPredictorSource` (section 03): `Fixture = 1, YouTubeApi = 2`. Its values match `DataSource`, so `(DataSource)source` is the mapping.

**How rejections are labelled (section 01's convention, implemented by section 09).** There is no rejection-reason enum. The label comes from which rule failed in a `Rejected` decision:

| Failed rule in the latest `Rejected` decision | Bucket in the report |
| --- | --- |
| `Subscribers` | `OverSubscriberCap` (25,000 or more at first sight) |
| `SubscribersVisible` | `SubscribersHidden` |
| `UploadHistoryAffordable` | `AgeUndeterminable` |
| `StratumCapacity` | `StratumFull` |
| `Age` | `TooOld` |
| `MinimumUploads` | `NeverReachedMinimumUploads` |
| no rule `Failed` (every rule `NotEvaluated`) | `EvaluationError` (reached after `MaxEvaluationAttempts`) |

The plan names five of these labels. `OverSubscriberCap` and `SubscribersHidden` are named here. Vanished channels have their own decision outcome (`EnrolmentOutcome.Vanished`) and their own `CohortStatus`. They are **never** counted as rejections.

**Quota accounting (section 05's `QuotaGuard`, which this report must mirror exactly)**, for the current quota day, bucket and source:

- spend is the sum of `Units` over **all** ledger rows, whatever their `Outcome` (`Reserved` and `Failed` both count);
- a bucket is closed for the rest of the day if any row has `Outcome == QuotaExceeded`;
- spend is filtered by `Source`, so fixture spend never counts against the live budget;
- the ceilings are `Quota.SharedDailyUnits` (Shared), `Quota.SearchDailyCalls` (Search) and `Quota.BatchGetStatsDailyCalls` (BatchGetStats), with defaults 4000, 90 and 5000;
- the quota day is the `America/Los_Angeles` calendar date, from `QuotaDay.For(DateTimeOffset)` in `src/PBA.Infrastructure/Services/FormatPredictor/QuotaDay.cs`.

If the report and the guard disagree, the owner reviews against wrong numbers. So the report reads the ledger by the same rules and never asks the guard.

**Retention health (section 06).**

- `IRetentionHealth` lives in `src/PBA.Application/Common/Interfaces/IRetentionHealth.cs`. Its `RetentionHealth` implementation is scoped and reads `ApplicationDbContext`. Its one method is `Task<RetentionHealthVerdict> CheckAsync(CancellationToken ct)`.
- `RetentionHealthVerdict(bool IsHealthy, string? Reason, RetentionRun? LastCompletedRun)` lives in `PBA.Application.Features.FormatPredictor.Retention`.
- The verdict is unhealthy when there is no completed run, when the last completed run is more than 26 hours old, or when it has any `FailedTables`.
- **`ApprovalDependentDeletesSkipped = true` is still healthy.** The downgrade guard skipped the deletes as a warning, not a failure. The plan says the status endpoint must make that skipped state impossible to miss.

**The collector's gate (section 08).** The collector runs a pass only when `Enabled` is true **and** `IRetentionHealth` says healthy ("can't delete, don't collect"). Otherwise it refuses with the code `RetentionUnhealthy`. The status verdict is computed from those same two inputs. It does not call the collector or depend on any member of `FormatPredictorCollectorService`.

**Repo conventions.**

- MediatR queries are `public static class X { public record Query(...) : IRequest<Result<TDto>>; public sealed class Handler(...) : IRequestHandler<...> }`. See `src/PBA.Application/Features/ChannelAnalytics/Queries/GetAnalyticsOverview.cs`. DTO records live in a `Dtos` folder (`Features/ChannelAnalytics/Dtos/ChannelAnalyticsDtos.cs`).
- `Result<T>` is `PBA.Domain.Common`, built with `Result<T>.Success(value)`.
- Endpoints use `ISender` plus `result.ToApiResult()` (`src/PBA.Api/Extensions/ResultExtensions.cs`), in a `MapGroup` with `WithTags`.
- No endpoint group in the API has auth; the deployment is tailnet-private. This endpoint follows that convention and adds none. It exposes no secrets: the approval reference is reported only as a bool.
- `Program.cs` registers `JsonStringEnumConverter`, so enums serialise as strings and property names as camelCase.
- MediatR scans only the `PBA.Application` assembly, so the handler must live there.
- Warnings are errors. Tests are named `Method_Scenario_Result` and use xUnit 2.9.3 and Moq.

## Layering: why the settings seam exists

`PBA.Application.csproj` references only `PBA.Domain`. The handler needs three things that live in Infrastructure:

- `FormatPredictorOptions` and its nested `Quota` and `Enrolment` options (section 03, `src/PBA.Infrastructure/Configuration/`);
- `QuotaDay.For` (section 05);
- the `TimeProvider`-driven "now".

The Application test project references Infrastructure, so **tests would not reveal a direct reference; only the production build would.** Section 06 resolved the same problem with `RetentionLimits` and `IRetentionHealth`. This section does the same: one interface in Application, one plain record, and the implementation in Infrastructure.

**Don't depend on `IQuotaGuard` either.** `TestWebApplicationFactory` (`tests/PBA.Api.Tests/TestWebApplicationFactory.cs`) removes every service whose type name starts with `Microsoft.EntityFrameworkCore`, and that includes `IDbContextFactory<ApplicationDbContext>`. The singleton `QuotaGuard` depends on that factory, so it can't be resolved in the endpoint test host. The handler reads the ledger through `IAppDbContext`, which the test factory re-registers on InMemory.

## Dependencies

- **Section 01:** the entities and enums above.
- **Section 02:** the `DbSet`s on `IAppDbContext`.
- **Section 03:** `FormatPredictorOptions` (`Enabled`, `DerivedMetricsApproved`, `ApprovalReference`, `ConfirmApprovalRevoked`, `Source`, `Quota`, `Enrolment.StratumTarget`) and `FormatPredictorSource`.
- **Section 05:** `QuotaDay.For` and `AddFormatPredictorDependencies` in `src/PBA.Infrastructure/DependencyInjection.cs`, where the new reader is registered.
- **Section 06:** `IRetentionHealth` and `RetentionHealthVerdict`, registered as scoped.
- **Section 07:** seeds the format definitions the strata are listed from.
- **Sections 08 and 09** produce the rows this report counts: `CohortChannel` rows, `EnrolmentDecision` rows and ledger spend. This section reads them and depends on none of their types.
- Blocks nothing. This is the slice 2 review stop.

---

## Tests first

### Handler tests: `tests/PBA.Application.Tests/FormatPredictor/GetFormatPredictorStatusHandlerTests.cs`

Follow `tests/PBA.Application.Tests/Features/ChannelAnalytics/GetAnalyticsOverviewHandlerTests.cs`:

- an InMemory `ApplicationDbContext` per test (`UseInMemoryDatabase(Guid.NewGuid().ToString())`);
- the handler constructed directly as `new GetFormatPredictorStatus.Handler(db, settingsReader, retentionHealth)`.

Test doubles:

- **Settings:** a Moq `IFormatPredictorSettingsReader` whose `Read()` returns a hand-built `FormatPredictorSettingsView`. The default helper uses `Enabled = true`, `Source = Fixture`, ceilings 4000/90/5000, `StratumTarget = 50` and `CurrentQuotaDay = 2026-07-01`.
- **Retention:** a Moq `IRetentionHealth` whose `CheckAsync` returns a hand-built `RetentionHealthVerdict`. Section 06 tests the verdict logic; here it is only an input.
- No `TimeProvider` is needed. The quota day comes in through the settings view, so no test reads the wall clock.

Helper stubs:

```csharp
private static FormatPredictorSettingsView Settings(bool enabled = true, FormatPredictorSource source = FormatPredictorSource.Fixture,
    bool approved = false, bool hasReference = false, bool confirmRevoked = false) { /* fixed day 2026-07-01, ceilings 4000/90/5000, target 50 */ }
private static CohortChannel Channel(Guid stratum, CohortStatus status, DataSource source = DataSource.Fixture) { /* FIXTURE_ or UC id by source */ }
private static EnrolmentDecision Decision(Guid channelId, EnrolmentOutcome outcome, DateTimeOffset at, EnrolmentRule? failed) { /* all six rules: failed rule Failed, earlier rules Passed, later NotEvaluated; failed == null and Rejected => all NotEvaluated */ }
private static QuotaLedgerEntry Ledger(QuotaBucket bucket, int units, QuotaCallOutcome outcome, DateOnly day, DataSource source = DataSource.Fixture) { ... }
private static async Task<FormatPredictorStatusDto> RunAsync(ApplicationDbContext db, FormatPredictorSettingsView s, RetentionHealthVerdict v) { /* asserts IsSuccess */ }
```

- **`Status_CountsByRule_QuotaPerBucket_RetentionHealth`**
  - **Formats:**
    - `A`: active, with channels;
    - `B`: active, with no channels;
    - `C`: inactive, with no channels.
  - **Fixture channels in A:**
    - 2 `Candidate`, 1 `Deferred`, 3 `Enrolled`, 1 `Vanished` (with a `Vanished` decision);
    - 7 `Rejected`, one for each bucket: six with a single failed rule each, and one with every rule `NotEvaluated`, which is `EvaluationError`;
    - 1 more `Rejected` channel with an older `Deferred` decision and a newer `Rejected` decision whose failed rule is `MinimumUploads`. This proves the **latest** decision is used.
  - **Ledger rows for 2026-07-01, Fixture:**
    - Shared: `Reserved` 1, `Succeeded` 2 and `Failed` 1;
    - Search: `Succeeded` 1 and `QuotaExceeded` 1.
  - **Ledger rows for 2026-06-30 (yesterday):** Shared `Succeeded` 50.
  - **Verdict:** healthy, with a `LastCompletedRun` that has `DeletedByTable = { ["CohortChannels"] = 3 }` and empty `FailedTables`.
  - **Assert strata:**
    - two strata, A and B; C is omitted because it is inactive and has no channels;
    - A shows candidates 2, deferred 1, enrolled 3, vanished 1;
    - A's rejected buckets are each 1, except `NeverReachedMinimumUploads`, which is 2;
    - A's `RejectedTotal` is 8 and equals the sum of the buckets, with `Unclassified` 0;
    - B is all zeros;
    - each stratum's `Target` is 50.
  - **Assert quota:**
    - three buckets, in enum order;
    - Shared: `Used` 4 (yesterday's 50 excluded), `Ceiling` 4000, not closed;
    - Search: `Used` 2, `Ceiling` 90, `ClosedForDay` true;
    - BatchGetStats: `Used` 0, `Ceiling` 5000, not closed;
    - `QuotaDay` is 2026-07-01.
  - **Assert retention:** `IsHealthy` true and `DeletedByTable` copied through.
  - **Assert the label:** `CountsLabel == GetFormatPredictorStatus.CountsLabel`.
  - **Assert nothing was written:** the ledger row count is unchanged after the call.
- **`Status_FiltersByActiveSource`**
  - Seed one format with:
    - Fixture channels (2 enrolled, 1 rejected for `Age`);
    - YouTubeApi channels (1 enrolled, 3 candidates);
    - ledger rows for both sources on the same day (Fixture Shared 5, YouTubeApi Shared 7).
  - With `Source = Fixture`: enrolled 2, `TooOld` 1, candidates 0, Shared `Used` 5.
  - With `Source = YouTubeApi`, on the same database (the settings double bypasses the startup validator): enrolled 1, candidates 3, rejected 0, Shared `Used` 7.
  - Also assert that `Flags.ActiveSource` echoes the setting each time.
- **`Status_ShowsSkippedApprovalDependentDeletes`**
  - The verdict is **healthy**, and its `LastCompletedRun` has `ApprovedAtRun = false`, `ApprovalDependentDeletesSkipped = true` and empty `FailedTables`. Settings have `approved: false`, `confirmRevoked: false`.
  - Assert `Retention.IsHealthy` is true and `Retention.ApprovalDependentDeletesSkipped` is true.
  - Assert `Warnings` contains an entry that mentions `FormatPredictor:ConfirmApprovalRevoked`.
  - Assert `Collector.WouldRunNow` is true. A skip warns; it does not block.
- **`Status_CollectorVerdict_ReflectsEnabledAndRetentionHealth`**: a `[Theory]` over `(enabled, healthy)`.
  - `(true, true)`: `WouldRunNow` true and `BlockedBy` empty.
  - `(false, true)`: blocked, with one entry starting `"Disabled"`.
  - `(true, false)`, where the verdict reason is `"no completed retention run"`: blocked, with one entry starting `"RetentionUnhealthy"` that contains the reason. `Warnings` also contains the reason.
  - `(false, false)`: both entries.
  - `RetentionUnhealthy` must be the `PublicChannelErrorCodes.RetentionUnhealthy` constant, not a retyped string.
  - With no completed run (`LastCompletedRun = null`), the retention DTO's run fields are null and nothing throws.

### Settings reader test: `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorSettingsReaderTests.cs`

- **`Read_MapsOptions_AndUsesPacificQuotaDay`**
  - Use a Moq `IOptionsMonitor<FormatPredictorOptions>` with non-default values: `Enabled` true, `ApprovalReference = "2026-12-01 ticket 123"`, `Quota.SearchDailyCalls = 80` and `Enrolment.StratumTarget = 40`.
  - Use section 05's `TestClock` at `2026-07-01T06:30:00Z`.
  - Assert every field maps across, `HasApprovalReference` is true, and `CurrentQuotaDay` is **2026-06-30**: 06:30 UTC is 23:30 the previous day in Pacific daylight time.
  - Assert that `ApprovalReference = "   "` maps to `HasApprovalReference == false`.

### Endpoint test: `tests/PBA.Api.Tests/Endpoints/FormatPredictorEndpointsTests.cs`

Follow `ChannelAnalyticsEndpointsTests`: `IClassFixture<TestWebApplicationFactory>` and `factory.CreateClient()`.

- **`StatusEndpoint_Returns200_WithOwnDataLabel`**
  - `GET /api/format-predictor/status` returns 200.
  - Parse the body with `JsonDocument`:
    - `countsLabel` equals `GetFormatPredictorStatus.CountsLabel`;
    - `flags.enabled` is false;
    - `flags.activeSource` is `"Fixture"`, from the real `appsettings.json` defaults;
    - `quota.buckets` has 3 entries;
    - the JSON contains no property named `approvalReference`, only `approvalReferenceSet`.
  - Why this works in the test host:
    - the handler depends only on `IAppDbContext` (re-registered on InMemory), `IRetentionHealth` (scoped over the InMemory `ApplicationDbContext`) and the singleton settings reader (`IOptionsMonitor` plus `TimeProvider`);
    - it never touches the removed `IDbContextFactory`.
  - The retention service's first pass fails on InMemory and is logged (section 06), so the verdict here is unhealthy. Don't assert on health in this test.

---

## Implementation

### 1. Settings view record: `src/PBA.Application/Features/FormatPredictor/Queries/FormatPredictorSettingsView.cs`

Namespace `PBA.Application.Features.FormatPredictor.Queries`.

```csharp
/// <summary>The configuration and clock facts the status query needs, as plain values.
/// Mapped from FormatPredictorOptions (Infrastructure) by FormatPredictorSettingsReader, so the
/// Application layer never references Infrastructure. The approval reference itself is never carried.</summary>
public sealed record FormatPredictorSettingsView(
    bool Enabled, bool DerivedMetricsApproved, bool HasApprovalReference, bool ConfirmApprovalRevoked,
    FormatPredictorSource Source, DateOnly CurrentQuotaDay,
    int SharedDailyUnits, int SearchDailyCalls, int BatchGetStatsDailyCalls, int StratumTarget);
```

### 2. Seam interface: `src/PBA.Application/Common/Interfaces/IFormatPredictorSettingsReader.cs`

```csharp
public interface IFormatPredictorSettingsReader
{
    /// <summary>Current settings (read fresh from options on every call) and today's Google quota day.</summary>
    FormatPredictorSettingsView Read();
}
```

### 3. Implementation: `src/PBA.Infrastructure/Services/FormatPredictor/FormatPredictorSettingsReader.cs`

```csharp
public sealed class FormatPredictorSettingsReader(
    IOptionsMonitor<FormatPredictorOptions> options, TimeProvider timeProvider) : IFormatPredictorSettingsReader
```

- Read `options.CurrentValue` on every call, and never cache it.
- `HasApprovalReference = !string.IsNullOrWhiteSpace(o.ApprovalReference)`.
- `CurrentQuotaDay = QuotaDay.For(timeProvider.GetUtcNow())`. Never repeat the zone string.
- Ceilings come from `o.Quota`, and `StratumTarget` from `o.Enrolment.StratumTarget`.
- Register it in `AddFormatPredictorDependencies` (section 05, `src/PBA.Infrastructure/DependencyInjection.cs`) with `services.AddSingleton<IFormatPredictorSettingsReader, FormatPredictorSettingsReader>();`. Both dependencies are singletons. The type sits in the `Services.FormatPredictor` namespace, so section 05's architecture test scans it automatically. It references no YouTube client.

### 4. DTOs: `src/PBA.Application/Features/FormatPredictor/Dtos/FormatPredictorStatusDtos.cs`

Namespace `PBA.Application.Features.FormatPredictor.Dtos`. Use records only, with `IReadOnlyList` and `IReadOnlyDictionary` on every public surface.

```csharp
public sealed record FormatPredictorStatusDto(
    string CountsLabel, FlagsDto Flags, QuotaStatusDto Quota, RetentionStatusDto Retention,
    CollectorHealthDto Collector, IReadOnlyList<StratumCountsDto> Strata, IReadOnlyList<string> Warnings);

public sealed record FlagsDto(bool Enabled, bool DerivedMetricsApproved, bool ApprovalReferenceSet,
    bool ConfirmApprovalRevoked, FormatPredictorSource ActiveSource);

public sealed record QuotaStatusDto(DateOnly QuotaDay, IReadOnlyList<QuotaBucketStatusDto> Buckets);
public sealed record QuotaBucketStatusDto(QuotaBucket Bucket, int Used, int Ceiling, int Remaining, bool ClosedForDay);

public sealed record RetentionStatusDto(bool IsHealthy, string? Reason,
    DateTimeOffset? LastRunStartedAt, DateTimeOffset? LastRunCompletedAt, bool? ApprovedAtRun,
    bool ApprovalDependentDeletesSkipped, IReadOnlyList<string> FailedTables,
    IReadOnlyDictionary<string, int> DeletedByTable);

public sealed record CollectorHealthDto(bool WouldRunNow, IReadOnlyList<string> BlockedBy);

public sealed record StratumCountsDto(Guid FormatId, string FormatKey, string FormatName, bool IsActive, int Target,
    int Candidates, int Deferred, int Enrolled, int Vanished, int RejectedTotal, RejectedByRuleDto RejectedByRule);

public sealed record RejectedByRuleDto(int OverSubscriberCap, int SubscribersHidden, int AgeUndeterminable,
    int StratumFull, int TooOld, int NeverReachedMinimumUploads, int EvaluationError, int Unclassified);
```

- `Remaining = Math.Max(0, Ceiling - Used)`.
- With no completed run, the nullable run fields are null, `ApprovalDependentDeletesSkipped` is false, and the collections are empty.
- `Unclassified` counts a `Rejected` channel whose latest decision isn't `Rejected`. Section 09 writes status and decision in one save, so it is expected to be 0. It exists so that `RejectedTotal` always equals the sum of the buckets, and a data-integrity slip shows up instead of vanishing.

### 5. Rejection classifier: `src/PBA.Application/Features/FormatPredictor/Queries/RejectionClassifier.cs`

```csharp
public enum RejectionBucket { OverSubscriberCap, SubscribersHidden, AgeUndeterminable, StratumFull,
                              TooOld, NeverReachedMinimumUploads, EvaluationError, Unclassified }

public static class RejectionClassifier
{
    /// <summary>Bucket for a Rejected channel, from its latest decision. Null or non-Rejected latest
    /// decision => Unclassified. No Failed rule => EvaluationError (section 09's convention). Otherwise the
    /// first Failed rule in EnrolmentRule order maps per the table in this section.</summary>
    public static RejectionBucket Classify(EnrolmentDecision? latest);
}
```

Use an exhaustive switch over `EnrolmentRule` with a throwing discard arm; warnings are errors. Put `RejectionBucket` in its own file in the same folder (one type per file).

### 6. The query: `src/PBA.Application/Features/FormatPredictor/Queries/GetFormatPredictorStatus.cs`

```csharp
public static class GetFormatPredictorStatus
{
    public const string CountsLabel =
        "PBA's own counts, from its own sample and its own quota ledger. Not YouTube figures.";

    public record Query : IRequest<Result<FormatPredictorStatusDto>>;

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader,
        IRetentionHealth retentionHealth) : IRequestHandler<Query, Result<FormatPredictorStatusDto>>
    { /* Handle + private helpers, each under 50 lines */ }
}
```

`Handle`, in order (every EF query is `AsNoTracking`):

1. `var s = settingsReader.Read();` and `var source = (DataSource)s.Source;`.
2. `var verdict = await retentionHealth.CheckAsync(ct);`.
3. **Quota.** Write two queries filtered on `QuotaDay == s.CurrentQuotaDay && Source == source`. Both translate on Npgsql and InMemory.
   - Group by `Bucket` and `Sum(Units)`.
   - The distinct buckets that have any `QuotaExceeded` row.

   Then emit one `QuotaBucketStatusDto` for each value of `Enum.GetValues<QuotaBucket>()`, with zero spend where there are no rows. The ceiling comes from an exhaustive switch (`Shared` gives `SharedDailyUnits`, `Search` gives `SearchDailyCalls`, `BatchGetStats` gives `BatchGetStatsDailyCalls`), with a throwing discard arm. This mirrors section 05's guard rule for rule.
4. **Status counts.** Run `CohortChannels.Where(c => c.Source == source)`, grouped by `(StratumFormatId, Status)`, and take `Count()`.
5. **Rejections.**
   - Join `EnrolmentDecisions` to `CohortChannels` on `CohortChannelId`, where `c.Source == source && c.Status == CohortStatus.Rejected`. Select the stratum ID, the channel ID and the decision.
   - Materialise, then group by channel **in memory** and pick the latest by `DecidedAt` (then `Id` as a tiebreak).
   - `Reasons` is jsonb behind a value converter, so it cannot be filtered in SQL.
   - Classify each channel with `RejectionClassifier`.
   - A rejected channel with no decision row is also classified (`Classify(null)` gives `Unclassified`). To catch it, take the rejected counts from step 4 and the buckets from this step, and put the difference into `Unclassified`.
   - Decisions are append-only, so a deferred-then-rejected channel has several rows. Only the latest counts.
6. **Strata.** Load `FormatDefinitions` (`Id`, `Key`, `Name`, `IsActive`).
   - Emit a stratum for every format that is active **or** has at least one channel of the active source.
   - Active formats with no channels appear with zeros, so empty strata are visible. That matters because the discovery planner fills the emptiest strata first.
   - Order by `Key`. `Target = s.StratumTarget`.
   - A channel whose `StratumFormatId` matches no format can't exist, because the FK is restricted. Don't handle it.
7. **Retention DTO.** Build it from `verdict` and `verdict.LastCompletedRun`.
8. **Collector verdict.** Start with an empty `BlockedBy` list.
   - If `!s.Enabled`, add `"Disabled: FormatPredictor:Enabled is false"`.
   - If `!verdict.IsHealthy`, add `$"{PublicChannelErrorCodes.RetentionUnhealthy}: {verdict.Reason}"`.
   - `WouldRunNow = BlockedBy.Count == 0`.
   - These are the same two conditions section 08's collector checks before each pass.
9. **Warnings.**
   - If `ApprovalDependentDeletesSkipped` is set on the last completed run, add: `"Approval-dependent deletes were skipped: a previous retention run saw approval and the current config says unapproved. Set FormatPredictor:ConfirmApprovalRevoked=true once revocation is confirmed."`
   - If retention is unhealthy, add `"Retention unhealthy: {Reason}"`.
10. Return `Result<FormatPredictorStatusDto>.Success(...)`. No path returns a failure: every input is local and already validated, and an exception from the database propagates as it does in the other query handlers.

The handler never resolves `IPublicChannelDataSource` or `IQuotaGuard`, and never calls `SaveChangesAsync`.

### 7. Endpoint: `src/PBA.Api/Endpoints/FormatPredictorEndpoints.cs`

```csharp
public static class FormatPredictorEndpoints
{
    public static void MapFormatPredictorEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/format-predictor").WithTags("FormatPredictor");
        group.MapGet("/status", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetFormatPredictorStatus.Query(), ct)).ToApiResult());
    }
}
```

In `src/PBA.Api/Program.cs`, add `app.MapFormatPredictorEndpoints();` right after `app.MapChannelAnalyticsEndpoints();`.

---

## Files

| Action | Path |
| --- | --- |
| Create | `src/PBA.Application/Common/Interfaces/IFormatPredictorSettingsReader.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Queries/FormatPredictorSettingsView.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Queries/GetFormatPredictorStatus.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Queries/RejectionClassifier.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Queries/RejectionBucket.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Dtos/FormatPredictorStatusDtos.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/FormatPredictorSettingsReader.cs` |
| Modify | `src/PBA.Infrastructure/DependencyInjection.cs`: register the reader in `AddFormatPredictorDependencies` |
| Create | `src/PBA.Api/Endpoints/FormatPredictorEndpoints.cs` |
| Modify | `src/PBA.Api/Program.cs`: `app.MapFormatPredictorEndpoints();` |
| Create | `tests/PBA.Application.Tests/FormatPredictor/GetFormatPredictorStatusHandlerTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorSettingsReaderTests.cs` |
| Create | `tests/PBA.Api.Tests/Endpoints/FormatPredictorEndpointsTests.cs` |

No migration, no `appsettings.json` change, no compose or `.env` change, no deploy and no flag flip.

## Done when

- Every test above passes under `dotnet test PBA.slnx`, along with the existing suite, with no warnings.
- `PBA.Application` still references only `PBA.Domain`. Prove it with a production build of `src/PBA.Application`, not just the tests.
- The API starts locally with the default configuration, and `GET /api/format-predictor/status` returns 200. Its JSON shows both gates off, source `Fixture`, three quota buckets, the retention verdict and one stratum for each seeded active format.
- The endpoint writes nothing: the ledger row count is the same before and after a call.
- **Slice 2 review stop:** the owner reviews the slice before any later slice starts.
