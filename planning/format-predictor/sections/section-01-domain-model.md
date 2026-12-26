# Section 01: Domain model (FormatPredictor entities, enums, reason record)

## What this section delivers

This section adds the domain types for the Format Predictor's slice 1: nine entity classes, ten enums and one small record. They hold fields only, with no behaviour. Everything else in slices 1 and 2 builds on them:

- section 02 maps them to Postgres;
- section 03 references `DataSource`;
- section 04 builds the data seam on `DataSource`;
- section 06 gives every entity a retention rule;
- section 09 writes `EnrolmentDecision` rows using `EnrolmentRule`, `RuleResult` and `EnrolmentReasonResult`.

**Depends on:** nothing. This is the first section.
**Blocks:** section-02-persistence, section-03-options, section-04-data-seam-fixtures.

This section does **not** cover:
- EF configuration, indexes, check constraints, cascade rules, `DbSet`s or migrations (section 02);
- the options enum `FormatPredictorSource` (section 03);
- retention rules (section 06).

Don't add navigation properties. The plan doesn't call for them, and section 02 configures the foreign keys without them (`HasOne<T>().WithMany().HasForeignKey(...)`).

## Background you need

### The feature in one paragraph

PBA (Personal Brand Assistant) is a self-hosted .NET 10 and Angular 19 app with one user. The Format Predictor estimates, for each of about 40 YouTube content formats, how likely it is that a brand-new, small, faceless channel's typical video passes 1k, 10k or 100k views by day 14. It does this by following a fair sample of genuinely new channels from the day they are found, failures included. Everything in slices 1 and 2 runs on synthetic fixture data only.

### Why every row has exactly one retention clock

YouTube's data rules limit how long other channels' data may be kept:
- 30 days at most unless PBA is approved as an audited analytics client;
- text always stays on the 30-day limit;
- stored statistics need an existence check every 30 days.

So every table belongs to exactly one **retention class**, and retention only ever deletes whole rows. **Key rows hold only IDs and our own derived facts.** Metadata and statistics are separate child rows of a key row. That keeps the 30-day metadata clock from ever deleting long-lived statistics.

| Class (`RetentionClass`) | Tables | Clock |
| --- | --- | --- |
| `Own` | `FormatDefinition`, `QuotaLedgerEntry`, `RetentionRun` | Not YouTube data. Format definitions are kept; the ledger and run log are kept for a configured age (400 days) |
| `Derived` | `CohortChannel` (key row), `EnrolmentDecision`, `DiscoveryRun`, `DiscoveryHit` | 30 days while unapproved; up to 36 months (configured) once approved |
| `Metadata` | `CohortChannelMetadata` | Deleted when `RefreshedAt` is older than 30 days. `RefreshedAt` may only be set when **every** column in that row was re-read by the same API call. Columns from different API calls live in different rows. |
| `Statistics` | `CohortChannelSnapshot` | 30 days while unapproved. Once approved, up to 36 months, but only while the parent's `LastConfirmedAt` is within 30 days. Deleted at once when the parent is `Vanished`. |
| `Text` | none in slices 1–2 | 30 days, always. First used in slice 3 or 4. The enum value exists now so the retention policy (section 06) can cover it. |

Each entity's **clock field** is the non-nullable timestamp that section 06's `RetentionRegistry` maps it to. These fields **must be non-nullable `DateTimeOffset`** (or the test below fails), and **must not have a wall-clock default** such as `= DateTimeOffset.UtcNow`. Retention tests control row age through `TimeProvider`, so the caller always sets the timestamp. The existing `ChannelMetricSnapshot.CapturedAt = DateTimeOffset.UtcNow` default is the pattern **not** to copy.

| Entity | Class | Clock field |
| --- | --- | --- |
| `FormatDefinition` | Own | `CreatedAt` |
| `QuotaLedgerEntry` | Own | `At` |
| `RetentionRun` | Own | `StartedAt` (not the nullable `CompletedAt`) |
| `CohortChannel` | Derived | `FirstFoundAt` |
| `EnrolmentDecision` | Derived | `DecidedAt` |
| `DiscoveryRun` | Derived | `RanAt` |
| `DiscoveryHit` | Derived | `FoundAt` |
| `CohortChannelMetadata` | Metadata | `RefreshedAt` |
| `CohortChannelSnapshot` | Statistics | `CapturedAt` |

`CohortChannel.LastConfirmedAt` is nullable on purpose. The statistics rule uses it as a parent-confirmation check, and it is never a registry clock.

### `Source` and the `FIXTURE_` rule

Every row derived from the API carries `DataSource Source`. Its values:
- `Unknown = 0`: the zero value, treated as live data;
- `Fixture`;
- `YouTubeApi`.

Fixtures get no exemption: they follow the same clocks. The repo is public, so synthetic channel IDs always start with `FIXTURE_`. Section 02 adds a database check constraint on every table that has a channel ID: `Source <> Fixture OR ChannelId LIKE 'FIXTURE_%'`. That constraint is why `CohortChannel` and `DiscoveryHit` carry `ChannelId` next to `Source`. It also compares against the **stored integer** of `DataSource.Fixture`, which is why enum numeric values are pinned (see the test below).

### Sampling-bias guard (why there are no view counts here)

The owner's earlier hand analysis failed because it studied winners first. Nothing in this model stores a view count. Entities hold only what enrolment and retention need. Views arrive in a later slice, in their own statistics tables.

## Build constraints (read before writing code)

- `Directory.Build.props` sets `<Nullable>enable</Nullable>` and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`. Every non-nullable `string` or collection property needs either `required` or a default. Otherwise you get CS8618, which fails the build.
- Ids are `Guid`, defaulting to `Guid.NewGuid()` with `init`, matching `ChannelMetricSnapshot` and `BrandRankingProfile`.
- YouTube IDs are `string`. Section 02 caps them at 64 characters; this section doesn't need to express that.
- All times are UTC `DateTimeOffset`. Quota and snapshot days are `DateOnly`.
- jsonb-backed collections use read-only interfaces (`IReadOnlyList<T>`, `IReadOnlyDictionary<K,V>`), defaulting to `[]` or `new Dictionary<K,V>()`, as `ChannelMetricSnapshot.Metrics` does.
- Use `init` for fields that never change after the row is written. Use `set` only where a later section mutates the row (listed per entity below).
- Enums go one per file in `PBA.Domain.Enums`, with **explicit numeric values**, following `SnapshotScope.cs` (`Account = 0, Video = 1`). Every one is stored as an `int`.

### Namespaces are load-bearing

- Entities: namespace **`PBA.Domain.Entities.FormatPredictor`**, folder `src/PBA.Domain/Entities/FormatPredictor/`. Section 06's coverage test finds entities by this namespace, so don't put them in `PBA.Domain.Entities`.
- Enums and the `EnrolmentReasonResult` record: namespace `PBA.Domain.Enums`, folder `src/PBA.Domain/Enums/`. The record sits here, not beside the entities, so the namespace walk never mistakes it for an entity.

## Tests first

There is no `PBA.Domain.Tests` project in this solution. Domain types are tested from `tests/PBA.Application.Tests` and `tests/PBA.Infrastructure.Tests`. Do **not** use the legacy `tests/PersonalBrandAssistant.*` projects. Test names follow `Method_Scenario_Result`, using xUnit 2.9.3.

### Governing test (written in section 06, listed here because it constrains this section)

- **`EveryFormatPredictorEntity_HasRetentionRule_WithNonNullableTimestamp`**, in `tests/PBA.Infrastructure.Tests/FormatPredictor/`.
  - It walks the built EF model.
  - For every entity type in the `PBA.Domain.Entities.FormatPredictor` namespace, it asserts that `RetentionRegistry` has an entry, and that the entry's timestamp property exists on the entity and is not nullable.
  - It applies no `Source` filter. A new entity added without a rule fails here.
  - It can't run until section 02 (EF model) and section 06 (`RetentionRegistry`) exist. This section's job is to make it passable: the right namespace, and a non-nullable clock field per the table above.

### Test runnable in this section

- **`StoredEnums_NumericValues_ArePinned`**, in `tests/PBA.Application.Tests/FormatPredictor/StoredEnumValuesTests.cs`. This test was added by this section; it is not in the original test plan.
  - Why: every enum here is stored as an `int`. Section 02's check constraint hard-codes `DataSource.Fixture`'s integer. `DataSource.Unknown = 0` has a stated meaning ("treat as live"). Reordering an enum would silently re-label existing rows.
  - Assert each member's integer value in the tables below, for example with one `[Theory]` and `[InlineData(typeof(...), "Name", value)]` rows, or one assertion block per enum.
  - Assert each enum's member count, so a new member added in the middle is caught.

```csharp
public class StoredEnumValuesTests
{
    // Pins the stored int of every FormatPredictor enum member; Fixture's value is
    // hard-coded in a Postgres check constraint and Unknown = 0 means "treat as live".
    [Fact] public void StoredEnums_NumericValues_ArePinned() { /* assert per table below */ }
}
```

**Section gate:** `dotnet build PBA.slnx` succeeds with warnings as errors, and `dotnet test PBA.slnx` passes, including the pinning test.

## Implementation

### Enums (`src/PBA.Domain/Enums/`, one file each, namespace `PBA.Domain.Enums`)

| Enum | Members (explicit values) | Meaning / used by |
| --- | --- | --- |
| `FormatLength` | `LikelyShort = 0`, `Long = 1`, `Either = 2` | A format's expected video length |
| `RatingStatus` | `Proposed = 0`, `ConfirmedByOwner = 1` | Feasibility and work ratings start proposed; the owner confirms them before results are shown |
| `CohortStatus` | `Candidate = 0`, `Deferred = 1`, `Enrolled = 2`, `Rejected = 3`, `Vanished = 4` | A channel's state in the sample |
| `EnrolmentOutcome` | `Enrolled = 0`, `Rejected = 1`, `Deferred = 2`, `Vanished = 3` | Outcome of one enrolment decision (see the note below on `Vanished`) |
| `EnrolmentRule` | `Subscribers = 0`, `SubscribersVisible = 1`, `UploadHistoryAffordable = 2`, `StratumCapacity = 3`, `Age = 4`, `MinimumUploads = 5` | Exactly the six enrolment rules; listed below |
| `RuleResult` | `Passed = 0`, `Failed = 1`, `NotEvaluated = 2` | Each rule's result within one decision |
| `DataSource` | `Unknown = 0`, `Fixture = 1`, `YouTubeApi = 2` | Where a row's data came from; `Unknown` is treated as live |
| `QuotaBucket` | `Shared = 0`, `Search = 1`, `BatchGetStats = 2` | YouTube quota buckets the ledger meters |
| `QuotaCallOutcome` | `Reserved = 0`, `Succeeded = 1`, `Failed = 2`, `QuotaExceeded = 3` | A ledger row's outcome; every outcome counts toward the ceiling |
| `RetentionClass` | `Own = 0`, `Derived = 1`, `Metadata = 2`, `Statistics = 3`, `Text = 4` | The retention classes in the table above |

**`EnrolmentRule` must contain exactly these six rules and nothing else.** A later test (`Evaluate_EveryRuleHasAResult`) requires every `EnrolmentRule` value to appear exactly once in every decision's reasons, so a pseudo-rule such as "EvaluationError" would break it. For reference (section 09 implements them):

| Rule | Fails when |
| --- | --- |
| `Subscribers` | count is 25,000 or more at first sight (checked only on the first evaluation) |
| `SubscribersVisible` | the subscriber count is hidden |
| `UploadHistoryAffordable` | `VideoCount` is greater than max pages × 50; the rejection is reported as `AgeUndeterminable` |
| `StratumCapacity` | the stratum already holds its target; reported as `StratumFull` |
| `Age` | 120 days or more since the first public upload; reported as `TooOld` |
| `MinimumUploads` | fewer than 3 public uploads: deferred, then rejected as `NeverReachedMinimumUploads` after 120 days |

The named rejection labels (`AgeUndeterminable`, `StratumFull`, `TooOld`, `NeverReachedMinimumUploads`) come from *which rule failed* plus the outcome. They are **not** a separate enum. Don't add a rejection-reason enum: that would change the agreed set of ten and section 02's schema.

**Plan gap resolved here: `EnrolmentOutcome.Vanished`.** The plan lists `EnrolmentOutcome` as `Enrolled | Rejected | Deferred`. Its enrolment section also says "a channel the API no longer returns becomes `Vanished`, **with a decision**, [and] stays in every denominator". The status endpoint reports vanished channels separately from rejected ones. Recording that decision as `Rejected` would put vanished channels into the rejected counts. So this section adds `Vanished = 3` to `EnrolmentOutcome`, consistent with `CohortStatus.Vanished`.

The other non-rule rejection, `EvaluationError`, needs no new value. It is reached after `MaxEvaluationAttempts` failed attempts and recorded as `Outcome = Rejected` with every rule `NotEvaluated`. That is the only `Rejected` shape with no `Failed` rule, which keeps it distinguishable in counts. Section 09 owns the convention; it is stated here only to explain why the enum needs no further members.

### Record (`src/PBA.Domain/Enums/EnrolmentReasonResult.cs`, namespace `PBA.Domain.Enums`)

```csharp
public sealed record EnrolmentReasonResult(EnrolmentRule Rule, RuleResult Result);
```

It is stored as jsonb inside `EnrolmentDecision.Reasons`. Section 02 provides the converter and comparer. Being a record, it gets value equality, which the jsonb comparer and the round-trip test rely on.

### Entities (`src/PBA.Domain/Entities/FormatPredictor/`, namespace `PBA.Domain.Entities.FormatPredictor`)

Give each class a one-line `<summary>` naming its retention class and what it is, plus field comments where the plan carries meaning (shown below). Unless stated otherwise, properties are `{ get; init; }`. Properties marked **set** are mutated by a later section.

**`FormatDefinition`** (Own; seeded in section 07; editable by the owner, and the seed never overwrites edits)
- `Guid Id`
- `required string Key`: unique slug
- `required string Name`, `required string Description`: **set**
- `FormatLength ExpectedLength`: **set**
- `IReadOnlyList<string> SearchQueries = []`: **set**; jsonb, 1 to 3 queries
- `int AiFeasibility`, `int WorkPerVideo`: **set**; 1..5, shown beside the odds and never blended into them. The domain type doesn't enforce the range.
- `RatingStatus RatingStatus`: **set**
- `bool IsActive`: **set**
- `DateTimeOffset CreatedAt`: the clock field

**`DiscoveryRun`** (Derived; one `search.list` call, date-ordered only)
- `Guid Id`
- `Guid FormatDefinitionId`
- `required string Query`
- `DateTimeOffset PublishedAfter`
- `DateTimeOffset RanAt`: the clock field
- `int ResultCount`
- `DataSource Source`

**`DiscoveryHit`** (Derived; every result of a run, in rank order; cascade-deleted with its run)
- `Guid Id`
- `Guid DiscoveryRunId`
- `int Rank`
- `required string VideoId`, `required string ChannelId`
- `DateTimeOffset FoundAt`: the clock field
- `DataSource Source`

**`CohortChannel`** (Derived **key row**; one per channel ever considered; parent of metadata, snapshots and decisions)
- `Guid Id`
- `required string ChannelId`: unique
- `Guid StratumFormatId`: the format whose query found the channel first. This is its sampling stratum, **not** its analysed format.
- `CohortStatus Status`: **set**
- `DateTimeOffset FirstFoundAt`: the clock field, and also the first-come-first-served processing order
- `DateTimeOffset? EnrolledAt`: **set**
- `int? AgeAtEnrolmentDays`: **set**
- `bool ReusedAccount`: **set**; a flag only, never a rejection
- `int EvaluationCount`: **set**
- `DateTimeOffset? NextEvaluationAt`: **set**
- `DateTimeOffset? LastConfirmedAt`: **set**; the last time the API returned this channel
- `DataSource Source`

**`EnrolmentDecision`** (Derived; append-only, so all properties are `init`; cascade-deleted with its channel)
- `Guid Id`
- `Guid CohortChannelId`
- `DateTimeOffset DecidedAt`: the clock field
- `EnrolmentOutcome Outcome`
- `IReadOnlyList<EnrolmentReasonResult> Reasons = []`: jsonb; each rule maps to `Passed`, `Failed` or `NotEvaluated`
- `required string RulesVersion`
- `DataSource Source`

**`CohortChannelMetadata`** (Metadata; every column comes from one `channels.list` call; refreshed in place)
- `Guid CohortChannelId`: init; both the primary key and the foreign key, cascade. There is **no** separate `Id`.
- `DateTimeOffset AccountCreatedAt`: **set**
- `required string UploadsPlaylistId`: **set**
- `DateTimeOffset RefreshedAt`: **set**; the clock field. Set it only when every column in the row was re-read by the same call.
- `DataSource Source`: **set**

**`CohortChannelSnapshot`** (Statistics; one per channel per quota day; cascade-deleted with its channel)
- `Guid Id`
- `Guid CohortChannelId`
- `DateOnly CapturedOn`
- `long? Subscribers`: null when hidden; the API rounds it to 3 significant figures
- `long VideoCount`
- `DateTimeOffset CapturedAt`: the clock field
- `DataSource Source`

**`QuotaLedgerEntry`** (Own; written by the quota guard in its own context **before** the upstream call)
- `Guid Id`
- `DateOnly QuotaDay`: the `America/Los_Angeles` calendar day
- `QuotaBucket Bucket`
- `required string Method`
- `int Units`
- `DataSource Source`
- `QuotaCallOutcome Outcome`: **set**; written as `Reserved`, then updated to `Succeeded`, `Failed` or `QuotaExceeded`
- `DateTimeOffset At`: the clock field

**`RetentionRun`** (Own; evidence for the YouTube audit)
- `Guid Id`
- `DateTimeOffset StartedAt`: the clock field
- `DateTimeOffset? CompletedAt`: **set**; written last
- `bool ApprovedAtRun`
- `bool ApprovalDependentDeletesSkipped`: **set**
- `IReadOnlyDictionary<string, int> DeletedByTable = new Dictionary<string, int>()`: **set**; jsonb
- `IReadOnlyList<string> FailedTables = []`: **set**; jsonb. An empty list means a clean run.

The full plan names only the scalar fields above. Add no other properties, behaviour or navigations.

## Files to create (20)

```
src/PBA.Domain/Entities/FormatPredictor/FormatDefinition.cs
src/PBA.Domain/Entities/FormatPredictor/DiscoveryRun.cs
src/PBA.Domain/Entities/FormatPredictor/DiscoveryHit.cs
src/PBA.Domain/Entities/FormatPredictor/CohortChannel.cs
src/PBA.Domain/Entities/FormatPredictor/EnrolmentDecision.cs
src/PBA.Domain/Entities/FormatPredictor/CohortChannelMetadata.cs
src/PBA.Domain/Entities/FormatPredictor/CohortChannelSnapshot.cs
src/PBA.Domain/Entities/FormatPredictor/QuotaLedgerEntry.cs
src/PBA.Domain/Entities/FormatPredictor/RetentionRun.cs
src/PBA.Domain/Enums/FormatLength.cs
src/PBA.Domain/Enums/RatingStatus.cs
src/PBA.Domain/Enums/CohortStatus.cs
src/PBA.Domain/Enums/EnrolmentOutcome.cs
src/PBA.Domain/Enums/EnrolmentRule.cs
src/PBA.Domain/Enums/RuleResult.cs
src/PBA.Domain/Enums/DataSource.cs
src/PBA.Domain/Enums/QuotaBucket.cs
src/PBA.Domain/Enums/QuotaCallOutcome.cs
src/PBA.Domain/Enums/RetentionClass.cs
src/PBA.Domain/Enums/EnrolmentReasonResult.cs
```

Test file to create:

```
tests/PBA.Application.Tests/FormatPredictor/StoredEnumValuesTests.cs
```

None of these names exists yet under `src/` (checked by searching for each type declaration), so there is no naming collision with existing types.

## Done when

- [ ] All 20 files exist with the namespaces, accessors and defaults above.
- [ ] No clock field has a wall-clock default, and every clock field in the retention table is a non-nullable `DateTimeOffset`.
- [ ] `EnrolmentRule` has exactly six members, and `EnrolmentOutcome` includes `Vanished = 3`.
- [ ] `StoredEnums_NumericValues_ArePinned` passes.
- [ ] `dotnet build PBA.slnx` passes with warnings as errors, and `dotnet test PBA.slnx` is green.
