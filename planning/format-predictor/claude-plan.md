# Format Predictor: implementation plan, slices 0 to 2

Revision 2. This revision folds in the review in `reviews/iteration-1-opus.md`; `claude-integration-notes.md` lists each change.

## What this is

Personal Brand Assistant (PBA) is a self-hosted .NET 10 and Angular 19 app with one user: its owner. It already publishes the owner's videos to YouTube and polls the owner's own channel statistics.

The Format Predictor is a new feature. It answers one question for each of about 40 YouTube content formats: *if a brand-new, small, faceless channel starts in this format today, what is the chance its typical video passes 1,000, 10,000 or 100,000 views by day 14, and how sure are we?*

It answers by following a fair sample of genuinely new channels from the day they're found, counting failures as well as successes. It then tests its own estimates on channels held out from the estimation.

The feature runs in nine slices. This plan covers:

- **Slice 0:** planning and policy work (done).
- **Slice 1:** storage, configuration, gates, quota metering and the retention job.
- **Slice 2:** finding and enrolling channels, on synthetic data only.

Later slices appear only where they constrain choices made now.

### Why the design looks the way it does

1. **YouTube's data rules** (`policy-notes.md`).
   - Other channels' data may be kept 30 days at most, unless YouTube approves PBA as an audited analytics client.
   - Even then, text such as titles stays on the 30-day rule.
   - Stored statistics need a check every 30 days that the item still exists.
   - Building new metrics needs approval.
   - Pooling across channel owners may not be allowed at all.

   So: two flags default to off. While approval is off, the composition of services makes live calls impossible, and a test proves it. A retention job deletes data on schedule whether or not the feature is on. If retention is failing, collection refuses to run. Everything before slice 6 runs on obviously fake synthetic data.
2. **Sampling bias.** The owner's earlier hand analysis failed by studying winners first. So the code that decides who joins the sample can't see view counts. Every channel found is recorded with how it was found, and every rejection with a reason.

### Ground rules for every slice

- Its own branch from `v2-rebuild` (or from the previous slice's merged branch), and a stop for the owner's review at the end.
- **Public repo:** no keys, no collected data, no models built from collected data in git. Synthetic IDs start with `FIXTURE_`; a database check constraint enforces it.
- **Don't change publishing, OAuth or existing analytics.** The stale upload-quota comments are a separate follow-up.
- **No deploys, no applied production migrations, no flag flips** without a go-ahead.
- New background work takes `TimeProvider`. Warnings are errors. Tests are named `Method_Scenario_Result`.

---

## Slice 0: plan, policy notes, application draft (done)

Files in `planning/format-predictor/`:

- `spec.md` (the owner's brief)
- `policy-notes.md`
- `youtube-audit-application.md` (the owner submits it; nothing in code does)
- `claude-research.md` (12 handoff-vs-code differences)
- `claude-interview.md` (owner questions with defaults)
- `claude-spec.md`
- this plan
- the review and integration notes

The exposed key in `CLAUDE.md` was replaced with a vault pointer. The value is still in public git history from commit `43984d6`; only revoking it fixes that. The Nexus source note, since moved into local memory, was checked and is clean. Nexus was retired on 2026-12-21, so nothing rewrites that section any more.

**Done when:** the owner approves this plan.

---

## Slice 1: storage, gates, quota guard, retention

**Done when:** tests prove that expired data is deleted on schedule (including after downtime), that a configuration slip can't mass-delete history, and that the quota stop halts collection at its ceiling and after Google reports exhaustion.

### 1.1 Data classes, and why every row has exactly one clock

Each table belongs to exactly one retention class, and retention is whole-row deletes only.

**Key rows hold only IDs and our own derived facts.** They are the parents. Metadata and statistics are separate children of a key row. Two consequences:

- the 30-day metadata clock can never delete 36-month statistics;
- statistics die only by their own clock, or when the item is confirmed gone.

| Class | Tables (slice 1) | Clock |
| --- | --- | --- |
| `Own` | `FormatDefinition`, `QuotaLedgerEntry`, `RetentionRun` | Not YouTube data. Format definitions are kept; ledger and run log are kept for a configured 400 days |
| `Derived` | `CohortChannel` (key row), `EnrolmentDecision`, `DiscoveryRun`, `DiscoveryHit` | 30 days while unapproved; up to 36 months (configured) once approved |
| `Metadata` | `CohortChannelMetadata` | Deleted when `RefreshedAt` is older than 30 days. `RefreshedAt` may only be set when **every** column in that row was re-read by the same call. Columns from different API calls live in different rows. |
| `Statistics` | `CohortChannelSnapshot` | 30 days while unapproved. Once approved: up to 36 months, **and only while the parent's `LastConfirmedAt` is within 30 days**; otherwise deleted. Also deleted immediately when the parent is `Vanished`. |
| `Text` | none in slices 1–2 | 30 days, always (first used in slice 3 or 4) |

The `LastConfirmedAt` rule is how the policy's "verify every 30 days that it still exists" duty becomes self-enforcing. If the existence check (built in slice 3) ever stops running, the long-lived statistics delete themselves instead of going stale.

**Every limit is applied with a safety margin** (`Retention:SafetyMarginDays`, default 1). The sweep deletes at 29 days for a 30-day rule, so an hourly sweep and short downtime still never cross 30.

**Every API-derived row carries `Source`.** The values are `Unknown` (zero, treated as live), `Fixture` and `YouTubeApi`. There is no exemption for fixtures: they follow the same clocks, and tests control age with `TimeProvider`. A check constraint on every table with a channel ID: `Source <> Fixture OR ChannelId LIKE 'FIXTURE_%'`.

**IDs** are kept in every class. Whether that's allowed at 36 months is question 3 in the application; the fallback is `claude-interview.md` Q7. Not built now: IDs appear only in key columns.

**Design fixed now for slice 3, which builds it:** `CohortVideo` will be a key row (video ID, channel, our derived `LikelyShort`). It will have:

- a `CohortVideoMetadata` child refreshed by `videos.batchGetStats` (publish time, duration);
- a separate `CohortVideoFlags` child refreshed by `videos.list` (made-for-kids, category);
- a `CohortVideoText` child (title);
- a `CohortVideoSnapshot` statistics child.

A monthly existence sweep keeps `LastConfirmedAt` current for the life of stored statistics. That costs about 1,200 batch-stats calls and about 40 `channels.list` units a month at 2,000 channels.

### 1.2 Entities (`src/PBA.Domain/Entities/FormatPredictor/`)

Fields only. Ids are `Guid`; YouTube IDs are strings (max 64); times are UTC `DateTimeOffset`.

```csharp
// Own. Seeded in slice 2.
class FormatDefinition {
    Guid Id; string Key;                        // unique slug
    string Name; string Description; FormatLength ExpectedLength;   // LikelyShort | Long | Either
    IReadOnlyList<string> SearchQueries;        // jsonb
    int AiFeasibility; int WorkPerVideo;        // 1..5, shown beside odds, never blended in
    RatingStatus RatingStatus;                  // Proposed | ConfirmedByOwner
    bool IsActive; DateTimeOffset CreatedAt;
}

// Derived. One search.list call (date order only in slice 2).
class DiscoveryRun {
    Guid Id; Guid FormatDefinitionId; string Query; DateTimeOffset PublishedAfter;
    DateTimeOffset RanAt; int ResultCount; DataSource Source;
}

// Derived. Every result of a run, in rank order. Cascade-deleted with its run.
class DiscoveryHit {
    Guid Id; Guid DiscoveryRunId; int Rank; string VideoId; string ChannelId;
    DateTimeOffset FoundAt; DataSource Source;
}

// Derived KEY ROW. One per channel ever considered.
class CohortChannel {
    Guid Id; string ChannelId;                  // unique
    Guid StratumFormatId;                       // format whose query found it first: the sampling stratum, not its analysed format
    CohortStatus Status;                        // Candidate | Deferred | Enrolled | Rejected | Vanished
    DateTimeOffset FirstFoundAt; DateTimeOffset? EnrolledAt;
    int? AgeAtEnrolmentDays; bool ReusedAccount;
    int EvaluationCount; DateTimeOffset? NextEvaluationAt;
    DateTimeOffset? LastConfirmedAt;            // last time the API returned this channel
    DataSource Source;
}

// Derived. Append-only; cascade-deleted with its channel.
class EnrolmentDecision {
    Guid Id; Guid CohortChannelId; DateTimeOffset DecidedAt;
    EnrolmentOutcome Outcome;                   // Enrolled | Rejected | Deferred
    IReadOnlyList<EnrolmentReasonResult> Reasons;   // jsonb: each rule -> Passed | Failed | NotEvaluated
    string RulesVersion; DataSource Source;
}

// Metadata. Every column comes from one channels.list call.
class CohortChannelMetadata {
    Guid CohortChannelId;                       // PK + FK, cascade
    DateTimeOffset AccountCreatedAt; string UploadsPlaylistId;
    DateTimeOffset RefreshedAt; DataSource Source;
}

// Statistics. One per channel per quota day; cascade-deleted with its channel.
class CohortChannelSnapshot {
    Guid Id; Guid CohortChannelId; DateOnly CapturedOn;
    long? Subscribers;                          // null when hidden; API rounds to 3 significant figures
    long VideoCount; DateTimeOffset CapturedAt; DataSource Source;
}

// Own. Written by the guard, in its own context, BEFORE the upstream call.
class QuotaLedgerEntry {
    Guid Id; DateOnly QuotaDay;                 // America/Los_Angeles calendar day
    QuotaBucket Bucket;                         // Shared | Search | BatchGetStats
    string Method; int Units; DataSource Source;
    QuotaCallOutcome Outcome;                   // Reserved | Succeeded | Failed | QuotaExceeded
    DateTimeOffset At;
}

// Own. Evidence for the audit.
class RetentionRun {
    Guid Id; DateTimeOffset StartedAt; DateTimeOffset? CompletedAt;   // completion written last
    bool ApprovedAtRun; bool ApprovalDependentDeletesSkipped;
    IReadOnlyDictionary<string, int> DeletedByTable;    // jsonb
    IReadOnlyList<string> FailedTables;                 // jsonb; empty = clean
}
```

Enums go in `src/PBA.Domain/Enums/`, one file each: `FormatLength`, `RatingStatus`, `CohortStatus`, `EnrolmentOutcome`, `EnrolmentRule`, `RuleResult`, `DataSource`, `QuotaBucket`, `QuotaCallOutcome`, `RetentionClass`. `EnrolmentReasonResult` is a record of `(EnrolmentRule Rule, RuleResult Result)`.

### 1.3 Persistence

- One `IEntityTypeConfiguration<T>` per entity in `src/PBA.Infrastructure/Data/Configurations/FormatPredictor/`, following `ChannelMetricSnapshotConfiguration.cs`:
  - `int` enums;
  - `jsonb` through a converter plus comparer (InMemory-safe);
  - `HasMaxLength` on IDs.
- Unique indexes:
  - `FormatDefinition.Key`
  - `CohortChannel.ChannelId`
  - `CohortChannelSnapshot (CohortChannelId, CapturedOn)`
- Non-unique indexes on every retention timestamp, on `Source`, and on `QuotaLedgerEntry (QuotaDay, Bucket, Source)`.
- The `Source`/`FIXTURE_` check constraints, as in 1.1.
- **Delete behaviour, stated per relationship:**
  - `CohortChannel` cascades to its metadata, snapshots and decisions.
  - `DiscoveryRun` cascades to its hits.
  - `FormatDefinition` is restricted (never cascades), because deleting a format must never delete a cohort.
- Add the `DbSet`s to `ApplicationDbContext` and `IAppDbContext`.
- **Register `IDbContextFactory<ApplicationDbContext>`** with the same options as the existing scoped context, for the quota guard only. The existing scoped registration is unchanged.
- **Migration:** `<timestamp>_AddFormatPredictor`, generated with the repo's `dotnet-ef` against `DesignTimeDbContextFactory`.
- **Prod script:** `scripts/migrate-add-format-predictor.sql`, generated with `dotnet ef migrations script <previous> AddFormatPredictor --idempotent` plus a hand-written header comment. That matches the six existing scripts. It is not applied to the Mac Mini without a go-ahead.

### 1.4 Configuration (`src/PBA.Infrastructure/Configuration/FormatPredictorOptions.cs`)

Section `FormatPredictor`; defaults go in `src/PBA.Api/appsettings.json`.

```csharp
sealed class FormatPredictorOptions {
    const string SectionName = "FormatPredictor";
    bool Enabled = false;
    // True when YouTube has accepted PBA's "Analytics & Reporting" use case for derived
    // metrics and extended storage. The cross-owner question is asked in the application
    // but its answer is not a precondition (owner decision, 2026-12-22).
    bool DerivedMetricsApproved = false;
    string? ApprovalReference;                  // required when approved: date + YouTube ticket/email reference
    bool ConfirmApprovalRevoked = false;        // see 1.6 downgrade guard
    FormatPredictorSource Source = Fixture;     // YouTubeApi arrives in slice 6
    QuotaOptions Quota; RetentionOptions Retention; EnrolmentOptions Enrolment; DiscoveryOptions Discovery;
}
```

**Validated at startup** (`AddOptions<T>().Bind(...).ValidateOnStart()` plus `IValidateOptions<FormatPredictorOptions>`). This is the first validated options class in the repo. A bad value stops the app; it never silently keeps data too long. The validator rejects:

- a text, metadata or unapproved clock plus the margin over 30 days;
- an approved clock over 36 months;
- a margin under 1 day;
- a ceiling above its bucket's Google limit;
- `DerivedMetricsApproved` without `ApprovalReference`;
- `Source = YouTubeApi` before slice 6;
- `Enabled && Source = Fixture` in the Production environment, so fixtures never land in the prod database;
- a host where the `America/Los_Angeles` zone can't be resolved. The quota clock depends on the operating system's time-zone data. The prod image is the Debian-based `aspnet:10.0`, which should carry it (moderate confidence), so it's checked at startup rather than assumed.

Gates are read through `IOptionsMonitor` on every pass. In prod, settings come from compose environment variables, which don't reload, so a restart is the real switch. The plan makes no "no restart needed" claim.

**API key:** slice 6's live client will read the existing, unused `Publishing:YouTube:ApiKey`. It is not used in slices 1–2.

### 1.5 The public-data seam, the gate and the quota meter

**Interface** (`src/PBA.Application/Common/Interfaces/IPublicChannelDataSource.cs`). It covers only what slices 1–2 need; slice 3 adds the video methods.

```csharp
interface IPublicChannelDataSource {
    DataSource Source { get; }
    Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct);           // Search bucket
    Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct); // <= 50, Shared
    Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct); // Shared
}
record SearchRequest(string Query, DateTimeOffset PublishedAfter, string? PageToken);   // always date order
record SearchPage(IReadOnlyList<SearchHit> Hits, string? NextPageToken);
record SearchHit(string VideoId, string ChannelId);
record ChannelFacts(string ChannelId, DateTimeOffset AccountCreatedAt, long? Subscribers,
                    long VideoCount, string UploadsPlaylistId);          // no views, no title, by design
record UploadsPage(IReadOnlyList<UploadItem> Items, string? NextPageToken);
record UploadItem(string VideoId, DateTimeOffset VideoPublishedAt);    // the VIDEO's publish time, not the playlist-add time
```

Failures come back as `Result` errors with stable codes: `QuotaExceeded`, `RateLimited`, `NotApproved`, `QuotaRefused`, `RetentionUnhealthy`, `NotFound`, `Upstream`.

**Approval gate** (`ApprovalGatedPublicChannelDataSource`, wraps live sources only). It refuses with `NotApproved`, and never calls the inner source, unless:

- `Enabled` is true;
- `DerivedMetricsApproved` is true;
- `ApprovalReference` is set.

**Quota meter** (`MeteredPublicChannelDataSource`) over the singleton `QuotaGuard`. Before each call it asks the guard to reserve the call's cost in its bucket for the current quota day.

- The guard serializes reservations with a `SemaphoreSlim`.
- It reads and writes the ledger through its **own** context from `IDbContextFactory`, committed immediately, so it can never flush or lose the caller's work.
- The cost table: search = 1 call in `Search`; channels and uploads pages = 1 unit each in `Shared`.

**Accounting rules (exact):**

- Every ledger row counts toward the ceiling, whatever its outcome:
  - `Reserved` counts, because a crash between call and update leaves one behind;
  - `Failed` counts, because Google charges invalid requests at least one point.
- A refused reservation writes nothing.
- A reservation is allowed when `used + cost <= ceiling`.
- A bucket is closed for the rest of its quota day when a **persisted** `QuotaExceeded` row exists for (day, bucket, source). Closure therefore survives a restart.
- Only Google's `quotaExceeded` reason closes a bucket, and only the bucket of the method that returned it. `rateLimitExceeded` and `userRateLimitExceeded` map to `RateLimited`: that call fails, and the run stops for that bucket until the next run. The bucket isn't closed.
- Spend is filtered by `Source`, so fixture spend never counts against the live budget.

**Quota day** uses the `America/Los_Angeles` IANA zone through `TimeZoneInfo`, matching Google's real reset at Pacific midnight. The upload pacer's fixed UTC-8 is deliberately not copied: the pacer's goal is to roll the day late, while the ledger's goal is to be accurate. Google's `quotaExceeded` remains the backstop.

**Why a ledger, when the upload pacer deliberately avoids one.** The pacer derives spend from bookings it already stores. The predictor has no bookings, only thousands of small calls. Its ledger counts only its own calls, against its own ceiling, and never claims to know the project's total spend.

**Default ceilings:**

| Setting | Default |
| --- | --- |
| `SharedDailyUnits` | 4,000 of 10,000 (leaves 6,000 for publishing metadata calls and the analytics poller) |
| `SearchDailyCalls` | 90 of 100 |
| `BatchGetStatsDailyCalls` | 5,000 of 10,000 (used from slice 3) |
| Google limits | Config too |

**Composition:**

| Source | Graph |
| --- | --- |
| Fixture | `Metered(Fixture)` |
| Live (slice 6) | `Gated(Metered(YouTube))`. The gate sits outside, so an unapproved call reserves nothing. |

There is exactly one registration of `IPublicChannelDataSource`, built by a factory that reads `Source`. No live implementation is ever registered unwrapped. A composition test checks the resolved graph.

**"Can't delete, don't collect."** The collector checks retention health before every run. It refuses (`RetentionUnhealthy`) if the last completed `RetentionRun` is older than 26 hours or has any `FailedTables`. The status endpoint shows the reason.

**Concurrency note** (in the guard's doc comment). A second machine running with flags on and the same key is a second collector on the same Google project, and this ledger can't see it.

### 1.6 Retention job

**Policy.** `RetentionPolicy.CutoffFor(RetentionClass, bool approved, RetentionOptions, DateTimeOffset now)` is a pure function in `src/PBA.Application/Features/FormatPredictor/Retention/`. It returns the delete-before time, limit minus margin, or null for "keep".

**Registry.** `RetentionRegistry` maps **every** FormatPredictor entity to (class, non-nullable timestamp property).

**Sweeper** (`RetentionSweeper`, `ExecuteDeleteAsync` per table, each table isolated):

1. Statistics whose parent is `Vanished`.
2. Statistics past their cutoff, or (approved) whose parent's `LastConfirmedAt` is older than 30 days minus the margin.
3. Metadata past its refresh cutoff.
4. Derived past its cutoff. Key rows go last, and cascades take any remaining children.
5. Own tables past their configured age.

A table that fails is logged, added to `FailedTables`, and the run continues. `CompletedAt` is written last.

**Downgrade guard.** Suppose the last completed run had `ApprovedAtRun = true` and current config says unapproved. Then the sweeper still runs the clocks that don't depend on approval (metadata, and the vanished-parent rule), runs the approval-dependent deletes at the **approved** limits instead of the 30-day ones (so the 36-month cap and the re-confirmation rule still apply), records `ApprovalDependentDeletesSkipped = true`, and logs an error. It keeps doing this until `ConfirmApprovalRevoked = true`. A dropped environment variable can then never wipe months of history.

The cost is that while unconfirmed, approval-dependent data can outlive the unapproved 30-day clock, but never the approved limits. That's deliberate. (Revised at the slice 1 review: the first version skipped these deletes outright, which left the data with no upper bound at all.) Real revocation by YouTube is rare and comes with notice. A config slip is common and silent. The status endpoint makes the skipped state impossible to miss.

**Hosted service** (`FormatPredictorRetentionService`): runs **at startup, then hourly**, with `TimeProvider` and the poller's loop shape. It runs **regardless of `Enabled`**: switching the feature off must never stop expiry.

### 1.7 Files (slice 1)

```
src/PBA.Domain/Entities/FormatPredictor/     9 entity files (1.2)
src/PBA.Domain/Enums/                        10 enum files + EnrolmentReasonResult record
src/PBA.Application/Common/Interfaces/       IPublicChannelDataSource.cs, PublicChannelRecords.cs, IQuotaGuard.cs, IAppDbContext.cs (+DbSets)
src/PBA.Application/Features/FormatPredictor/Retention/   RetentionPolicy.cs, RetentionRegistry.cs
src/PBA.Infrastructure/Configuration/        FormatPredictorOptions.cs (+ nested), FormatPredictorOptionsValidator.cs
src/PBA.Infrastructure/Data/ApplicationDbContext.cs        (+DbSets)
src/PBA.Infrastructure/Data/Configurations/FormatPredictor/   one per entity
src/PBA.Infrastructure/Data/Migrations/      <ts>_AddFormatPredictor (+ Designer, snapshot)
src/PBA.Infrastructure/Services/FormatPredictor/
    QuotaDay.cs  QuotaGuard.cs  MeteredPublicChannelDataSource.cs  ApprovalGatedPublicChannelDataSource.cs
    PublicChannelDataSourceFactory.cs  FixturePublicChannelDataSource.cs  SyntheticWorld.cs
    RetentionSweeper.cs  FormatPredictorRetentionService.cs  RetentionHealth.cs
src/PBA.Infrastructure/DependencyInjection.cs   AddFormatPredictorDependencies(), incl. AddDbContextFactory
src/PBA.Api/appsettings.json                 FormatPredictor section, everything off
scripts/migrate-add-format-predictor.sql     generated, idempotent
```

**`SyntheticWorld`** is a seeded, deterministic generator of `FIXTURE_` channels and uploads. Its traits are controllable: account age, first upload, upload pace, subscribers (including hidden), video count, existence, and per-video views. Views are held internally even though the slice 1–2 interface never exposes them, so slice 2's view-blindness test can vary them.

### 1.8 Tests (slice 1)

**Unit tests** (`tests/PBA.Application.Tests/FormatPredictor/`):

- `CutoffFor_EachClass_AppliesLimitMinusMargin`
- `CutoffFor_StatisticsUnapproved_Is30DaysMinusMargin`
- `CutoffFor_StatisticsApproved_IsConfiguredMonths`
- `CutoffFor_DerivedUnapproved_Is30DaysMinusMargin`
- `CutoffFor_OwnWithNoLimit_ReturnsNull`

**Options** (`tests/PBA.Infrastructure.Tests/FormatPredictor/OptionsValidationTests.cs`):

- `Validate_LimitPlusMarginOver30_Fails`
- `Validate_ApprovedMonthsOver36_Fails`
- `Validate_MarginUnder1Day_Fails`
- `Validate_CeilingAboveGoogleLimit_Fails`
- `Validate_ApprovedWithoutReference_Fails`
- `Validate_YouTubeApiSourceBeforeSlice6_Fails`
- `Validate_EnabledFixtureInProduction_Fails`
- `Validate_Defaults_Succeed`
- `Defaults_BothGatesOff` (reads the real `appsettings.json`, like `CutoverTests`)

**Gate and composition:**

- `Gate_NotApproved_EveryInterfaceMethodMakesZeroInnerCalls`. Reflection invokes every method on `IPublicChannelDataSource`, so a method added in slice 3 can't escape. This one test covers the class.
- `Gate_EnabledFalse_ZeroInnerCalls`
- `Gate_ApprovedWithoutReference_ZeroInnerCalls`
- `Gate_AllConditionsMet_PassesThrough`
- `Composition_FixtureSource_ResolvesMeteredFixture`. Builds the real container from `AddFormatPredictorDependencies`.
- `Composition_NoUnwrappedLiveSourceRegistered`. Scans the service collection for any `IPublicChannelDataSource` registration other than the factory.
- `Architecture_FormatPredictorNeverReferencesOAuthClientOrGoogleSdk`. Scans the FormatPredictor types for references to `IYouTubeApiClient` or `Google.Apis.*`.

**Quota** (InMemory plus a settable test clock; the ledger is asserted through a **separate** context):

- `Reserve_CommitsLedgerRowBeforeInnerCall` (the fake inner source reads the ledger via its own context during the call)
- `Reserve_UsedPlusCostEqualsCeiling_Allowed`
- `Reserve_UsedPlusCostExceedsCeiling_RefusedAndNothingWritten`
- `ReservedAndFailedRows_CountTowardCeiling`
- `QuotaExceeded_ClosesOnlyThatBucket_ForRestOfDay`
- `ClosedBucket_SurvivesRestart` (new guard instance, same database)
- `RateLimited_DoesNotCloseBucket`
- `ClosedBucket_ReopensAtPacificMidnight_SummerAndWinter`
- `QuotaDay_LosAngelesZoneResolves` (dev machine), and the startup validation covers the container
- `FixtureSpend_DoesNotCountAgainstLiveBudget`
- `CallerFailure_DoesNotLoseLedgerRows` (the caller's context throws and is cleared; the ledger rows remain)

**Retention** (Testcontainers Postgres, because InMemory can't run `ExecuteDeleteAsync`; this follows the `ChannelAnalyticsDbFixture` pattern):

- `Sweep_StatisticsUnapproved_DeletedAtLimitMinusMargin_KeptJustBefore` (clock at the boundary ± 1 minute)
- `Sweep_StatisticsApproved_KeptPast30Days_WhileParentConfirmed`
- `Sweep_StatisticsApproved_DeletedWhenParentUnconfirmedFor30Days`
- `Sweep_VanishedParent_ChannelSnapshotsDeleted_KeyRowAndDecisionsKept`
- `Sweep_MetadataNotRefreshed_Deleted_StatisticsSurvive` (proves the clocks are decoupled)
- `Sweep_FixtureRows_FollowSameClocks`
- `Sweep_UnknownSource_TreatedAsLive`
- `Sweep_OneTableFails_OthersSwept_FailedTablesRecorded` (failure injected with a `DbCommandInterceptor` that throws on one table's `DELETE`)
- `Sweep_ApprovalDropped_SkipsApprovalDependentDeletes_UntilRevocationConfirmed`
- `Sweep_ApprovalRevocationConfirmed_DeletesNormally`
- `RetentionService_RunsAtStartup_AndWhenFeatureDisabled`
- `RetentionService_AfterDowntime_FirstRunCatchesUp` (clock jumps 3 days)
- `RetentionHealth_StaleOrFailedLastRun_CollectorRefuses`
- `CheckConstraint_FixtureSourceWithRealLookingId_Rejected`
- `Migration_AppliesAndRollsBack`

**Coverage:**

- `EveryFormatPredictorEntity_HasRetentionRule_WithNonNullableTimestamp`. Walks the EF model for every entity in the namespace, with no `Source` filter.

---

## Slice 2: discovery and enrolment, on fixtures

**Done when:**

- tests prove view counts can't affect who is enrolled;
- every rejection is stored with a reason for every rule;
- a failing channel can't stall the run or corrupt other rows.

### 2.1 Format list

`src/PBA.Infrastructure/Data/Seed/format-definitions.json` holds about 40 formats, loaded by `FormatDefinitionSeedService` at startup. Like `IBrandRankingProfileSeedService`, it adds missing keys and never overwrites edits.

- Each entry has 1 to 3 queries, an expected length, and **proposed** AI-feasibility and work-per-video ratings.
- Dull formats are included on purpose (for example "slideshow of public-domain photos with captions", "silent screen recording"), so the study can find that exciting formats don't win.
- The owner confirms the ratings before results are shown (Q6).

### 2.2 One collector service

`FormatPredictorCollectorService` is the **only** hosted service that calls the data source.

- It runs daily, only when `Enabled`, and only when retention is healthy (1.5).
- Each run executes its steps in sequence: discovery, then enrolment. Slice 3 appends tracking and the existence sweep.
- Retention is a separate service because it must run when the collector doesn't.

### 2.3 Discovery (`DiscoveryPlanner` + discovery step)

**Planner.** It spreads the day's search ceiling across active formats whose stratum isn't full, giving the emptiest strata first claim. That's a fairness rule.

**Each call.** `search.list`, type video, ordered by **date**, published within the last N days (default 7).

- The call becomes a `DiscoveryRun`, and each result a `DiscoveryHit` with rank and time.
- New channel IDs become `CohortChannel` rows (`Candidate`), with the stratum set to the format whose query found them first.

**Relevance-ordered discovery is not built.** The owner's brief allows storing those finds but never counting them. Nothing needs them yet, and they bring a winner-biased path the sampling would then have to guard against. They can be added later, with the frame-reset rule recorded in the review.

**Stratum vs analysed format.** The query that found a channel is its sampling stratum only. Its analysed format comes from the slice 4 labels, and the mismatch rate will be reported.

### 2.4 Enrolment (pure `EnrolmentRules` + `EnrolmentEvaluator`)

**Rules** (`src/PBA.Application/Features/FormatPredictor/Enrolment/`):

```csharp
static EnrolmentVerdict Evaluate(EnrolmentFacts facts, EnrolmentOptions options, DateTimeOffset now);
record EnrolmentFacts(DateTimeOffset AccountCreatedAt, long? Subscribers, long VideoCount,
                      DateTimeOffset? FirstUploadAt, long? PublicUploadsSeen, bool UploadHistoryComplete);
record EnrolmentVerdict(EnrolmentOutcome Outcome, IReadOnlyList<EnrolmentReasonResult> Reasons,
                        int? AgeDays, bool ReusedAccount, bool NeedsUploadHistory);
```

`EnrolmentFacts` has no field that can carry a view count, so the rules cannot read views.

"Days" means whole elapsed 24-hour periods, in UTC.

**Cheap rules** run first, on `channels.list` data alone:

| Rule | Fails when | Result |
| --- | --- | --- |
| `Subscribers` | count ≥ 25,000 **at first sight** | Rejected. Checked only on the first evaluation; a deferred channel re-checked later is never rejected for growing (owner decision Q8, 2026-12-22) |
| `SubscribersVisible` | count hidden | Rejected; counted and shown in results |
| `UploadHistoryAffordable` | `VideoCount` > max pages × 50 | Rejected as `AgeUndeterminable`, **without paging** |
| `StratumCapacity` | stratum already holds its target (default 50) | Rejected as `StratumFull`, so over-cap channels are known. Checked before paging, because it costs no quota. |

If any cheap rule fails, the channel is rejected immediately: no upload paging, and the remaining rules are recorded as `NotEvaluated`.

**History rules** run only when the cheap rules pass. The evaluator pages uploads newest-first to the end. Young channels are paged too, which is usually one page.

| Rule | Fails when | Result |
| --- | --- | --- |
| `Age` | days since **first public upload** ≥ 120 (owner decision Q2, 2026-12-22) | Rejected as `TooOld` |
| `MinimumUploads` | fewer than 3 public uploads | **Deferred**, re-checked weekly. When the channel passes 120 days without reaching 3, it's rejected as `NeverReachedMinimumUploads` (kept separate from `TooOld` so slice 5 can treat quitters as failures if the owner agrees, Q8) |

- `ReusedAccount` is set when the account predates the first upload by more than 365 days (configured). It's flagged, never rejected.
- `AgeAtEnrolmentDays` is stored.
- Every decision carries `RulesVersion` from config.

**Evaluator:**

- Candidates and due re-checks are processed in `FirstFoundAt` order (first-come-first-served, so cap filling can't correlate with success), in batches of up to 50 per `channels.list`.
- Per channel, all writes (metadata, snapshot, decision, status, `LastConfirmedAt`) are staged and saved **once, at the end**. On failure, `ChangeTracker.Clear()` and the run continues (the poller's pattern). The ledger is unaffected, because it uses its own context.
- `EvaluationCount` is incremented on each attempt. At `MaxEvaluationAttempts` (default 5), the channel is `Rejected` as `EvaluationError` and stays in the counts.
- A channel the API no longer returns becomes `Vanished`, with a decision. It stays in every denominator.
- `QuotaRefused`, `QuotaExceeded` or `RateLimited` ends the run cleanly. Unprocessed channels keep their status and come first next run.

### 2.5 Status endpoint

`GET /api/format-predictor/status`: MediatR query `GetFormatPredictorStatus`, returning `Result<T>`, mapped like `ChannelAnalyticsEndpoints`. It reports:

- both flags, whether an approval reference is set, and the active source;
- today's quota per bucket against its ceiling;
- the last retention run, including failed tables and any skipped approval-dependent deletes;
- the collector's health verdict;
- per stratum, filtered by the active source: candidates, deferred, enrolled, rejected by rule, vanished.

Every count is labelled as PBA's own. It exists so the owner can check slice 2 at the review stop. There is no UI in this slice.

### 2.6 Files (slice 2)

```
src/PBA.Infrastructure/Data/Seed/format-definitions.json
src/PBA.Infrastructure/Services/FormatPredictor/
    FormatDefinitionSeedService.cs  FormatPredictorCollectorService.cs  DiscoveryPlanner.cs  DiscoveryStep.cs  EnrolmentEvaluator.cs
src/PBA.Application/Features/FormatPredictor/Enrolment/   EnrolmentRules.cs, EnrolmentFacts.cs, EnrolmentVerdict.cs
src/PBA.Application/Features/FormatPredictor/Queries/     GetFormatPredictorStatus.cs (+ DTOs)
src/PBA.Api/Endpoints/FormatPredictorEndpoints.cs         + MapFormatPredictorEndpoints() in Program.cs
src/PBA.Infrastructure/Configuration/FormatPredictorOptions.cs   (+ Enrolment, Discovery)
```

### 2.7 Tests (slice 2)

**View blindness:**

- `Enrolment_TwoWorldsDifferingOnlyInViews_ProduceIdenticalDecisions`. Two `SyntheticWorld`s share a seed. World B's views are scaled by seeded random factors from 0 to 1,000, some zeroed; the seed is logged for reproduction. The test asserts identical enrolled, rejected, deferred and vanished sets, identical per-rule results, and identical order.
- `EnrolmentFacts_HasNoViewCarryingField`. The single reflection tripwire.

**Rules** (pure):

- `Evaluate_CheapRuleFails_NoHistoryNeeded_RestNotEvaluated`
- `Evaluate_VideoCountOverPagingCap_AgeUndeterminableWithoutPaging`
- `Evaluate_AllPass_Enrolled_AgeRecorded`
- `Evaluate_TwoUploads_Deferred`
- `Evaluate_Deferred_Past120Days_NeverReachedMinimumUploads`
- `Evaluate_DeferredChannelGrewPast25000_NotRejectedForSize`
- `Evaluate_HiddenSubscribers_Rejected`
- `Evaluate_OldAccountNewFirstUpload_EnrolledAndFlaggedReused`
- `Evaluate_YoungAccount_StillNeedsHistory_FirstUploadKnownWhenEnrolled`
- `Evaluate_Boundaries_119And120Days_24999And25000Subs`

**Discovery:**

- `Discovery_EveryHitRecordedWithQueryRankTime`
- `Discovery_AlwaysDateOrder`
- `Planner_EmptiestStrataFirst`
- `Planner_FullStrataGetNoSearches`
- `Collector_Disabled_MakesNoCalls`
- `Collector_RetentionUnhealthy_MakesNoCalls`

**Evaluator robustness:**

- `Evaluator_ThrowAfterMetadataStaged_NoRowsForThatChannel_LedgerRowsKept_OthersDecided`
- `Evaluator_SameChannelFailsRepeatedly_RejectedAsEvaluationErrorAtMaxAttempts`
- `Evaluator_QuotaRefusedMidBatch_UnprocessedKeepStatus_NextRunResumesFirst`
- `Evaluator_RateLimited_StopsRun_BucketStillOpen`
- `Evaluator_StratumFull_LaterCandidatesRejected_InFoundOrder_WithoutPaging`
- `Evaluator_ChannelDisappears_Vanished_StaysInCounts`
- `EveryDecision_CarriesRulesVersion`

**Seed and endpoint:**

- `Seed_AddsMissing_NeverOverwritesOwnerEdits`
- `SeedFile_AtLeast40Formats_AllRatingsProposed`
- `Status_CountsByRule_QuotaPerBucket_RetentionHealth`
- `Status_FiltersByActiveSource`

---

## Risks, named up front

1. **YouTube may not approve a one-person private app at all, or may never answer.** Unknown. The policy's own examples (leaderboards, growth curves across creators) show cross-owner comparison is the intended use for approved clients, so the III.E.2(b) clause is a question to ask, not a likely blocker. Slices 1–2 hold their value either way: the seam takes another lawful source.
2. **The sample selects on outcome in two places the brief itself specifies.** Owner decision (Q8): the size cap is checked at first sight only, and slice 5 reports every rate two ways, with quitters counted as failures as the headline and quitters left out as the optimistic figure.
   - The 25,000-subscriber cap rejects channels that took off early.
   - The 3-upload minimum drops channels that quit early.

   The code records enough (`NeverReachedMinimumUploads`, age at enrolment, video count at first evaluation) for slice 5 to show or correct for this. The rules themselves are the owner's call (Q8).
3. **Date-ordered discovery favours prolific uploaders.** A channel posting daily is far likelier to appear in a 7-day window. The first-evaluation snapshot keeps `VideoCount`, so slice 5 can weight for it.
4. **Discovery yield is unknown** until slice 6 runs live.
5. **`videos.batchGetStats` support in the .NET SDK** is unverified (pinned 1.75.0.4207). It matters from slice 3. The fallback is one typed `HttpClient` call behind the same seam.
6. **Docker is required** for the retention tests, as for the existing persistence tests.

## Notes for later slices

- **Slice 3:** now planned in full in `claude-plan-slice-3.md` (sections 11 to 17). The original notes were:
  - video key/metadata/flags/text/statistics tables, per 1.1;
  - `GetVideoStatsAsync`/`GetVideoDetailsAsync`, plus a test that the fake source throws if they're called during discovery or enrolment;
  - the monthly existence sweep;
  - `ViewCountEpochs` (2025-03-31, 2026-08-27, 2026-11-16);
  - the batch-stats 600-calls-a-minute limit.
- **Slice 6:** read `contentDetails.videoPublishedAt`, not the playlist item's `publishedAt`.
- **Separate follow-up, not this feature:** the upload pacer and connector still say an upload costs 1,600 of the 10,000 shared units. That has been false since 2026-06-01.
