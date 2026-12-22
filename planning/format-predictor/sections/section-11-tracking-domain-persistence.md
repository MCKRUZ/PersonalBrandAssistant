# Section 11: Tracking domain and persistence

## What this section delivers

This section gives slice 3's daily tracking somewhere to store its data. It adds:

1. **Seven entities** in `src/PBA.Domain/Entities/FormatPredictor/`: `CohortVideo` (the derived key row), `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`, `CohortVideoSnapshot`, `CohortVideoOutcome` (keyed by video and day) and `CohortChannelTracking` (keyed by channel). Fields only, no behaviour, no navigation properties.
2. **Two enums** in `src/PBA.Domain/Enums/`: `VideoTrackingStatus` and `ReadingStatus`, with explicit integer values that `StoredEnumValuesTests` pins.
3. **Seven EF configurations** in `src/PBA.Infrastructure/Data/Configurations/FormatPredictor/`. They set up the cascades from `CohortChannel` and `CohortVideo`, the `FIXTURE_` check constraint on `CohortVideo`, a reading-shape check constraint on `CohortVideoOutcome`, unique indexes and retention-clock indexes.
4. **Seven `DbSet`s** on `ApplicationDbContext` and `IAppDbContext`.
5. **The `AddFormatPredictorTracking` migration** and its generated idempotent production script `scripts/migrate-add-format-predictor-tracking.sql`.
6. **Postgres tests** (Testcontainers) for constraints, cascades, uniqueness, round-trips and the migration's up and down.

**Depends on:**
- section 01, for the existing entities and enums;
- section 02, for `FixtureIdConstraint`, the configuration conventions, `ChannelAnalyticsDbFixture` usage and the migration and script workflow;
- section 10, which is the end of slice 2.

**Not in this section (later sections own these):**
- retention registration of the seven tables, their clocks, the vanished-parent deletes and the coverage test belong to **section 15**;
- `FormatPredictorTrackingOptions`, `Quota.BatchGetStatsPerMinute` and `TrackingThresholds` belong to **section 12**;
- writing rows belongs to **section 16**: `TrackingStep`, `VideoSettler`, `ChannelVanishRule`;
- the existence sweep and the wider status report belong to **section 17**.

**Blocks:** sections 13, 15 and 16. **Build sections 11 and 15 together** (gap 1).

---

## Background you need

PBA is a self-hosted .NET 10 app with one user. The Format Predictor follows a fair sample of new YouTube channels. Slice 3 watches every **enrolled** channel for 60 days, registers each new video, reads its views once per quota day, and stores the day-7 and day-14 results as **our own derived flags**. All data is synthetic `FIXTURE_` data. No live YouTube call exists.

**Retention classes decide the table split** (plan point 4 and `claude-plan.md` section 1.1). There is one retention class and one clock per table, and retention only ever deletes whole rows:

| Table | Class | Filled by | Retention clock column |
| --- | --- | --- | --- |
| `CohortVideos` (key row) | Derived | tracking | `FirstSeenAt` |
| `CohortVideoMetadata` (publish time, duration) | Metadata | `videos.batchGetStats` | `RefreshedAt` |
| `CohortVideoFlags` (made for kids, category) | Metadata | `videos.list` | `RefreshedAt` |
| `CohortVideoText` (title) | Text (first use of `RetentionClass.Text`) | `videos.list` | `RefreshedAt` |
| `CohortVideoSnapshots` (views, likes, comments, one per quota day) | Statistics | `videos.batchGetStats` | `CapturedAt` |
| `CohortVideoOutcomes` (day-7 or day-14 result, one row each) | Derived | tracking | `SettledAt` |
| `CohortChannelTracking` (how well each channel was watched) | Derived | tracking | `StartedAt` |

Every video table hangs off `CohortVideo`. `CohortVideo` and `CohortChannelTracking` hang off `CohortChannel`. Every one of these relationships uses **database-level** `ON DELETE CASCADE`, because section 06's sweeper (and section 15's rules) delete with `ExecuteDeleteAsync`, which bypasses the change tracker. A child row therefore never outlives its parent.

**Key rows hold only IDs and our own observations.** YouTube's publish time is Metadata and lives in `CohortVideoMetadata`. The key row holds only times derived from it (`SettleBy`, `EarlySettleBy`) and our own observation times (`LastSeenAt`, `AbsentSince`, `VanishedAt` and so on). Plan point 8 lets these outlive the raw rows.

**Outcome rows are written once and never changed** (plan point 5). An outcome row exists only after its day resolves, so `ReadingStatus` has no `Pending` value. A vanish is a fact on the key row, not a reading status.

### Types from earlier sections (names are fixed; do not redefine)

These are the real `CohortChannel` properties (namespace `PBA.Domain.Entities.FormatPredictor`, no navigation properties):
- init-only: `Guid Id` (defaults to `Guid.NewGuid()`), `required string ChannelId`, `Guid StratumFormatId`, `DateTimeOffset FirstFoundAt`, `DataSource Source`;
- settable: `CohortStatus Status`, `DateTimeOffset? EnrolledAt` (slice 3 treats "was enrolled" as `EnrolledAt != null`), `int? AgeAtEnrolmentDays`, `bool ReusedAccount`, `int EvaluationCount`, `DateTimeOffset? NextEvaluationAt`, `DateTimeOffset? LastConfirmedAt`.

Style precedents to copy:
- **`CohortChannelMetadata`**: `Guid CohortChannelId { get; init; }` is both primary key and foreign key. Its columns are settable, including `DateTimeOffset RefreshedAt` and `DataSource Source { get; set; }`. The configuration calls `ToTable("CohortChannelMetadata")`, sets up `HasOne<CohortChannel>().WithOne().HasForeignKey<CohortChannelMetadata>(m => m.CohortChannelId).OnDelete(DeleteBehavior.Cascade)`, and indexes `RefreshedAt` and `Source`.
- **`CohortChannelSnapshot`**: `Guid Id { get; init; } = Guid.NewGuid()`, `DateOnly CapturedOn` (the Pacific quota day from `QuotaDay.For`), `DateTimeOffset CapturedAt` (the retention clock), all init-only. It has a unique index `(CohortChannelId, CapturedOn)`, and that index also serves as the FK index.
- **`FixtureIdConstraint.Sql(string column)`** (internal, `PBA.Infrastructure.Data.Configurations.FormatPredictor`) returns `"Source" <> 1 OR left("<column>", 8) = 'FIXTURE_'`. The `1` comes from `(int)DataSource.Fixture`.
- Repo conventions: every enum uses `.HasConversion<int>()`; tables, columns and indexes keep EF default names; YouTube IDs are `HasMaxLength(64)`; free text is unbounded.

Enums already in `PBA.Domain.Enums`:
- `DataSource`: `Unknown = 0`, `Fixture = 1`, `YouTubeApi = 2`;
- `RetentionClass`, which already has `Text = 4`. Section 15 uses it; this section adds nothing to it.

Synthetic video IDs from `SyntheticChannelGenerator` already start with `FIXTURE_v...`, so the new constraint accepts them.

Test infrastructure:
- `ChannelAnalyticsDbFixture` in `tests/PBA.Infrastructure.Tests/Data/ChannelAnalyticsPersistenceTests.cs` (namespace `PBA.Infrastructure.Tests.Data`) starts `pgvector/pgvector:pg16`, runs the full `MigrateAsync()` and exposes `CreateContext()`.
- The existing `FormatPredictorPersistenceTests` show the helper shape: `Unique(prefix)`, a `T0` with zero offset, and `SaveSqlStateAsync`, which asserts `DbUpdateException` wrapping `PostgresException` and returns `SqlState`.

---

## Plan gaps resolved in this section

Each item changes what you build. Items 6 to 9 add columns the plan does not list. They are here because sections 16 and 17 cannot work without them, and adding them later would need a second migration.

1. **`RetentionCoverageTests` goes red here and turns green in section 15.**
   - `EveryFormatPredictorEntity_HasRetentionRule_WithNonNullableTimestamp` walks the real model, asserts `Assert.Equal(9, entities.Count)`, and requires a `RetentionRegistry` rule per entity.
   - Once the seven entities exist, it fails with "Expected 9, Actual 16".
   - **Resolution:** do not edit that test, and do not add placeholder rules. Section 15 owns both the count change to 16 and the rules. Build sections 11 and 15 together and commit them together; no commit or push happens between them.
   - To make section 15 possible, every retention clock named in the table above is a **non-nullable `DateTimeOffset`**, because the coverage test checks exactly that.

2. **The `FIXTURE_` constraint goes only on `CohortVideo`.** The plan says every table with a video or channel ID gets it. Of the seven tables, only `CohortVideo` has a string YouTube ID column (`VideoId`). The other tables are keyed by `Guid`. Slice 1 is the precedent: `CohortChannelMetadata` holds `UploadsPlaylistId` and has no constraint. **Resolution:** add one constraint, `CK_CohortVideos_FixtureIdPrefix`, built with `FixtureIdConstraint.Sql(nameof(CohortVideo.VideoId))`.

3. **`Source` on all seven tables.** Slice 1's rule is that every row carries `Source`. **Resolution:**
   - every new entity has `DataSource Source`, stored as an int and indexed;
   - it is init-only on rows that are never rewritten (`CohortVideo`, `CohortVideoSnapshot`, `CohortVideoOutcome`, `CohortChannelTracking`);
   - it is settable on the three refreshed-in-place rows, as on `CohortChannelMetadata`.

4. **Index the retention clocks too.** Besides plan 3.1's `CohortVideo` indexes (`Status`, `SettleBy`, `AbsentSince`, `LastConfirmedAt`) and the unique snapshot index, also index:
   - every retention clock: `FirstSeenAt`, the three `RefreshedAt`s, `CapturedAt`, `SettledAt` and `StartedAt`;
   - every `Source` column;
   - `EarlySettleBy` (item 6).

5. **Outcome row shape.**
   - `Day` is an `int`. There is no `Day IN (7, 14)` check, because `EarlyReadingDay` and `ReadingDay` are options.
   - Levels are **three fixed columns**: `Level1`, `Level2`, `Level3` as `long`, with flags `ReachedLevel1` to `ReachedLevel3` as `bool?`. Section 12's validator pins exactly three ascending levels, and fixed columns need no jsonb converter for InMemory.
   - The epoch is stored as the **start date of the view-count epoch the video was published in**, `DateOnly? EpochStartedOn`, never as an index into the config list. An index would shift if someone inserted an earlier date. It is null when the publish time predates every configured boundary. It sits next to `bool CrossedEpochChange`. Section 14's `EpochClassification` returns exactly these two values.
   - The age is `double? AgeHours`, the real age of the chosen reading.
   - Check constraint `CK_CohortVideoOutcomes_MissingHasNoReading`: `AgeHours` and all three `ReachedLevelN` are null **exactly when** `Status = Missing`. Build the SQL from `(int)ReadingStatus.Missing`, the same way `FixtureIdConstraint` uses the enum.

6. **`CohortVideo.EarlySettleBy` (new column).** The plan stores only the day-14 deadline (`SettleBy`). The deadline settle pass must also write day-7 `Missing` rows, including for videos with **no metadata row** (stats reads never succeeded, or the video vanished and its metadata was deleted), where no publish time is available. **Resolution:** add `DateTimeOffset EarlySettleBy` (publish + `EarlyReadingDay` + `LateToleranceDays`), derived and recomputed exactly when `SettleBy` is (plan point 7). Section 16 sets both, using section 14's `DayReading.Deadline`.

7. **`CohortVideoOutcome.DueAt` (new column).** Slice 5 classifies a `Missing` row on day N as "deleted before day N" when `AbsentSince <= publish + N days` (plan point 8). For a vanished video the publish time has been deleted with its metadata. **Resolution:** store `DateTimeOffset DueAt` = publish + `Day` days, a derived instant written with the row.

8. **`CohortVideo.PublishTimeMismatch` (new column).** The status report counts publish-time mismatches (plan point 7). The uploads-page time can't be stored, because it is Metadata. **Resolution:** `bool PublishTimeMismatch`, our own observation. Section 16 sets it when the first stats publish time differs from the uploads-page time by more than an hour.

9. **Restart-safe channel bookkeeping on `CohortChannelTracking` (two new columns).**
   - `DateOnly? LastChannelCheckOn`: the quota day of the last `channels.list` check made through `ChannelVanishRule`. A channel with `AbsentSince` set and no check on this quota day is queued. `AbsentSince`, set when an uploads check comes back not-found, is the stored "channel check pending" marker.
   - `DateOnly? LastUploadsCheckOn`: the quota day of the last uploads check, whether it succeeded or failed. So a second pass on the same quota day neither re-checks nor double-counts, and a failed channel is retried the next day (plan 3.3).

   `LastConfirmCheckOn` and both of these are `DateOnly?` because they hold a Pacific quota day, like `CapturedOn`.

10. **Table and `DbSet` names**, fixed here because the migration test and section 15 use the strings:

    | Entity | `DbSet` / table | Key |
    | --- | --- | --- |
    | `CohortVideo` | `CohortVideos` | `Id` |
    | `CohortVideoMetadata` | `CohortVideoMetadata` (singular, as `CohortChannelMetadata`) | `CohortVideoId` |
    | `CohortVideoFlags` | `CohortVideoFlags` | `CohortVideoId` |
    | `CohortVideoText` | `CohortVideoText` (singular) | `CohortVideoId` |
    | `CohortVideoSnapshot` | `CohortVideoSnapshots` | `Id` |
    | `CohortVideoOutcome` | `CohortVideoOutcomes` | `(CohortVideoId, Day)` |
    | `CohortChannelTracking` | `CohortChannelTracking` (singular) | `CohortChannelId` |

11. **Shapes that sections 13, 14 and 16 must match.** Section 13's `VideoStats` and `VideoDetails` map straight onto these columns:
    - `PublishedAt` is `DateTimeOffset`;
    - `DurationSeconds` is `int`;
    - `Views` is `long`, and `Likes` and `Comments` are `long?`;
    - `Title` is `string`, `MadeForKids` is `bool`, and `CategoryId` is `string`.

---

## Tests first

Conventions:
- xUnit 2.9.3, `Method_Scenario_ExpectedResult` names, Arrange-Act-Assert.
- Postgres tests run on Testcontainers `pgvector/pgvector:pg16`. They **fail rather than skip** when Docker is missing.
- Every `DateTimeOffset` has a zero offset. No wall clock is read.
- Rows are unique per test (`FIXTURE_` plus a `Guid` suffix), because a class shares one database.

### 1. `tests/PBA.Application.Tests/FormatPredictor/StoredEnumValuesTests.cs` (extend)

- Add to `Members`:
  - `VideoTrackingStatus`: `Tracking` 0, `Finished` 1, `Vanished` 2;
  - `ReadingStatus`: `OnTime` 0, `Late` 1, `Missing` 2.
- Add `[InlineData(typeof(VideoTrackingStatus), 3)]` and `[InlineData(typeof(ReadingStatus), 3)]` to `StoredEnums_MemberCount_IsPinned`.
- `ReadingStatus.Missing`'s value is hard-coded into a check constraint, so renumbering it must fail here first.

### 2. `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorTrackingPersistenceTests.cs` (new)

`public class FormatPredictorTrackingPersistenceTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>`.

Own small helpers, copied in shape from `FormatPredictorPersistenceTests`: `SeedFormatAsync`, `SeedChannelAsync(source)`, `Video(channelId, videoId, source)` with every non-nullable column set, builders for each child row, and `SaveSqlStateAsync`. Keep the file under 400 lines; if it grows past that, split the cascade tests into `FormatPredictorTrackingCascadeTests.cs`.

- **`CheckConstraint_FixtureVideoWithRealLookingId_Rejected`**: a `[Theory]` with stems `"dQw4realLooking"` and `"FIXTUREXabc"`. A `CohortVideo` with `Source = Fixture` and `VideoId = Unique(stem)` fails with `23514`. The `FIXTUREX` case proves that `_` is matched literally.
- **`CheckConstraint_FixtureVideoPrefixOrLiveSource_Accepted`**: a Fixture video with a `FIXTURE_` ID and a `YouTubeApi` video with a real-looking ID both save in one `SaveChangesAsync`.
- **`UniqueIndex_VideoId_RejectsDuplicateAcrossChannels`**: the same `VideoId` under two different channels fails with `23505`.
- **`ForeignKey_VideoForMissingChannel_Rejected`**: a `CohortVideo` whose `CohortChannelId` is a fresh `Guid` fails with `23503`.
- **`UniqueIndex_VideoSnapshotPerVideoPerDay_RejectsDuplicate`**: a second snapshot for the same `(CohortVideoId, CapturedOn)` fails with `23505`. A snapshot for the next `CapturedOn`, and one for another video on the same day, both save.
- **`PrimaryKey_OutcomePerVideoPerDay_RejectsDuplicate`**: a day-7 row and a day-14 row for one video both save. A second day-14 row for that video fails with `23505`. This is the database half of "no path can write a row twice" (plan point 5).
- **`PrimaryKey_OneToOneTables_RejectSecondRow`**: a `[Theory]` over `Metadata`, `Flags`, `Text` and `Tracking`. A second row with the same key fails with `23505`.
- **`CheckConstraint_OutcomeReadingShape_EnforcedBothWays`**: a `[Theory]` of invalid shapes, each failing with `23514`: `Missing` with `AgeHours = 340`; `Missing` with `ReachedLevel2 = true`; `OnTime` with `AgeHours = null`; `Late` with `ReachedLevel3 = null`. A separate `[Fact]` shows a valid `Missing` row (age and all flags null) and a valid `OnTime` row (age and all three flags set) both save.
- **`DeleteChannel_CascadesThroughVideosToEveryTable`**: seed two channels, each with a tracking row and two videos, each video with metadata, flags, text, two snapshots and a day-7 and a day-14 outcome. Delete one channel with `ExecuteDeleteAsync`. Through a fresh context, every row in all seven tables belonging to it is gone, and the sibling channel's full tree is intact, with counts asserted per table.
- **`DeleteVideo_CascadesToItsChildren_TrackingAndSiblingsStay`**: same seed; delete one video with `ExecuteDeleteAsync`. Its metadata, flags, text, snapshots and outcomes are gone. Its channel, the channel's tracking row and the other video's tree remain.
- **`RoundTrip_EveryColumn_ReadsBackEqual`**: write one row per table with every nullable column set to a distinctive non-default value (`DateOnly` days, `AgeHours = 339.75`, `LikelyShort = false`, `EpochStartedOn = 2026-08-27`, levels 1,000, 10,000 and 100,000, `Likes = null`, `Comments = 0`, a 300-character non-ASCII `Title`). Read back through a fresh context; each property equals what was written, enums included. Repeat with every nullable column null and check they come back null.

### 3. `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorTrackingMigrationTests.cs` (new)

Own container, no class fixture, because it migrates down. Copy the shape of `FormatPredictorMigrationTests`: an `NpgsqlDataSourceBuilder` with `EnableDynamicJson()` and `UseVector()`, `to_regclass` checks, and `GetService<IMigrator>().MigrateAsync(PreviousMigration)`.

- **`TrackingMigration_AppliesAndRollsBack`**
  - `PreviousMigration = "20261222165524_AddFormatPredictor"` (confirm it is still the newest before this one; see Implementation 5).
  - Migrate fully. Assert the seven tables exist, and that `CK_CohortVideos_FixtureIdPrefix` and `CK_CohortVideoOutcomes_MissingHasNoReading` exist in `pg_constraint`.
  - Migrate down to `PreviousMigration`. The seven tables are gone. The nine slice 1 tables (the `Tables` list in `FormatPredictorMigrationTests`) and both slice 1 constraints still exist.

Leave `FormatPredictorMigrationTests` unchanged and run it to confirm it still passes.

---

## Implementation

### 1. Enums: `src/PBA.Domain/Enums/`

`VideoTrackingStatus.cs`:

```csharp
/// <summary>A tracked video's state. Finished = its day-14 outcome row exists. Vanished = two counted misses
/// or its channel vanished; never read again. Stored as int; values pinned by StoredEnumValuesTests.</summary>
public enum VideoTrackingStatus { Tracking = 0, Finished = 1, Vanished = 2 }
```

`ReadingStatus.cs`:

```csharp
/// <summary>How a day-7 or day-14 outcome was resolved. No Pending: a row exists only once its day resolves.
/// Missing's value is used by CK_CohortVideoOutcomes_MissingHasNoReading.</summary>
public enum ReadingStatus { OnTime = 0, Late = 1, Missing = 2 }
```

Write each member on its own line with its explicit value, as `CohortStatus.cs` does.

### 2. Entities: `src/PBA.Domain/Entities/FormatPredictor/`

File-scoped namespace `PBA.Domain.Entities.FormatPredictor;` with `using PBA.Domain.Enums;`, as the existing entities do. A one-line `<summary>` per class naming its retention class and what fills it.

**`CohortVideo.cs`** (Derived key row; clock `FirstSeenAt`):

| Property | Type | Access | Meaning |
| --- | --- | --- | --- |
| `Id` | `Guid` | init, `= Guid.NewGuid()` | |
| `VideoId` | `required string` | init | YouTube video ID |
| `CohortChannelId` | `Guid` | init | FK, cascade |
| `FirstSeenAt` | `DateTimeOffset` | init | When an uploads page first listed it. Retention clock |
| `SettleBy` | `DateTimeOffset` | set | publish + `ReadingDay` + `LateToleranceDays` (plan point 7) |
| `EarlySettleBy` | `DateTimeOffset` | set | publish + `EarlyReadingDay` + `LateToleranceDays` (gap 6) |
| `Status` | `VideoTrackingStatus` | set | |
| `ConsecutiveMisses` | `int` | set | Counted misses since last seen |
| `LastMissAt` | `DateTimeOffset?` | set | Set only by a counted miss (20-hour rule) |
| `LastConfirmedAt` | `DateTimeOffset?` | set | Last time the API returned it. Keeps approved statistics alive |
| `LastSeenAt` | `DateTimeOffset?` | set | Last time any call returned it |
| `AbsentSince` | `DateTimeOffset?` | set | First omitted read since last seen. A confirm check is pending while this is set |
| `LastConfirmCheckOn` | `DateOnly?` | set | Quota day of the last confirm check |
| `VanishedAt` | `DateTimeOffset?` | set | |
| `ReappearedAt` | `DateTimeOffset?` | set | A vanished video listed again; it is not revived |
| `PublishTimeMismatch` | `bool` | set | Gap 8 |
| `LikelyShort` | `bool?` | set | Null until duration is known |
| `Source` | `DataSource` | init | |

**`CohortVideoMetadata.cs`** (Metadata; every column from one `batchGetStats` result; refreshed in place): PK and FK `Guid CohortVideoId { get; init; }`; settable `DateTimeOffset PublishedAt`, `int DurationSeconds`, `DateTimeOffset RefreshedAt` (retention clock; set only when every column was re-read by the same call), `DataSource Source`.

**`CohortVideoFlags.cs`** (Metadata, from `videos.list`): PK and FK `Guid CohortVideoId { get; init; }`; settable `bool MadeForKids`, `required string CategoryId`, `DateTimeOffset RefreshedAt`, `DataSource Source`.

**`CohortVideoText.cs`** (Text, from `videos.list`; the 30-day clock always applies): PK and FK `Guid CohortVideoId { get; init; }`; settable `required string Title`, `DateTimeOffset RefreshedAt`, `DataSource Source`.

**`CohortVideoSnapshot.cs`** (Statistics; one per video per quota day; all init-only): `Guid Id = Guid.NewGuid()`, `Guid CohortVideoId`, `DateOnly CapturedOn`, `long Views`, `long? Likes`, `long? Comments` (null when hidden or disabled), `DateTimeOffset CapturedAt` (retention clock), `DataSource Source`.

**`CohortVideoOutcome.cs`** (Derived; written once, never changed; all init-only):
- keys `Guid CohortVideoId` and `int Day`, together the primary key;
- `DateTimeOffset SettledAt` (retention clock);
- `DateTimeOffset DueAt` (publish + `Day` days, gap 7);
- `ReadingStatus Status`, `double? AgeHours`;
- `long Level1`, `long Level2`, `long Level3`;
- `bool? ReachedLevel1`, `bool? ReachedLevel2`, `bool? ReachedLevel3`;
- `DateOnly? EpochStartedOn`, `bool CrossedEpochChange`;
- `bool? LikelyShort` (the guess at settle time; null means unknown);
- `DataSource Source`.

Summary comment: "Our judgement, never YouTube's number. Flags and age are null exactly when Status is Missing."

**`CohortChannelTracking.cs`** (Derived coverage record; one per enrolled channel):
- PK and FK `Guid CohortChannelId { get; init; }`, `DateTimeOffset StartedAt { get; init; }` (retention clock), `DataSource Source { get; init; }`;
- settable: `int UploadsChecksSucceeded`, `int UploadsChecksFailed`, `DateTimeOffset? LastSuccessfulCheckAt`, `DateOnly? LastUploadsCheckOn`, `DateTimeOffset? WindowClosedAt`, `int ConsecutiveMisses`, `DateTimeOffset? LastMissAt`, `DateTimeOffset? AbsentSince`, `DateOnly? LastChannelCheckOn`.

Comment on `UploadsChecksFailed`: only errors, rate limits and quota stops count as failures; not-found is not a coverage failure (plan point 6).

### 3. Configurations: `src/PBA.Infrastructure/Data/Configurations/FormatPredictor/`

One file per entity, namespace `PBA.Infrastructure.Data.Configurations.FormatPredictor`, picked up by `ApplyConfigurationsFromAssembly`. Every enum `.HasConversion<int>()`. Every `Source` indexed.

- **`CohortVideoConfiguration`**: `HasKey(Id)`; `VideoId` required, `HasMaxLength(64)`, unique index; `HasOne<CohortChannel>().WithMany().HasForeignKey(v => v.CohortChannelId).OnDelete(DeleteBehavior.Cascade)`; `ToTable(t => t.HasCheckConstraint("CK_CohortVideos_FixtureIdPrefix", FixtureIdConstraint.Sql(nameof(CohortVideo.VideoId))))`; indexes on `Status`, `SettleBy`, `EarlySettleBy`, `AbsentSince`, `LastConfirmedAt`, `FirstSeenAt`, `Source`.
- **`CohortVideoMetadataConfiguration`**: `ToTable("CohortVideoMetadata")`, `HasKey(CohortVideoId)`, `HasOne<CohortVideo>().WithOne().HasForeignKey<CohortVideoMetadata>(m => m.CohortVideoId).OnDelete(Cascade)`, indexes on `RefreshedAt` and `Source`.
- **`CohortVideoFlagsConfiguration`**: same shape, `ToTable("CohortVideoFlags")`. `CategoryId` required, `HasMaxLength(32)`.
- **`CohortVideoTextConfiguration`**: same shape, `ToTable("CohortVideoText")`. `Title` required with **no** max length.
- **`CohortVideoSnapshotConfiguration`**: `HasKey(Id)`, FK to `CohortVideo` with cascade, unique index `(CohortVideoId, CapturedOn)`, indexes on `CapturedAt` and `Source`.
- **`CohortVideoOutcomeConfiguration`**: `HasKey(o => new { o.CohortVideoId, o.Day })`; FK to `CohortVideo` with `WithMany()` and cascade; indexes on `SettledAt` and `Source`; check constraint `CK_CohortVideoOutcomes_MissingHasNoReading`, SQL built in a private static method from `(int)ReadingStatus.Missing`:
  `("Status" = 2 AND "AgeHours" IS NULL AND "ReachedLevel1" IS NULL AND "ReachedLevel2" IS NULL AND "ReachedLevel3" IS NULL) OR ("Status" <> 2 AND "AgeHours" IS NOT NULL AND "ReachedLevel1" IS NOT NULL AND "ReachedLevel2" IS NOT NULL AND "ReachedLevel3" IS NOT NULL)`
- **`CohortChannelTrackingConfiguration`**: `ToTable("CohortChannelTracking")`, `HasKey(CohortChannelId)`, `HasOne<CohortChannel>().WithOne().HasForeignKey<CohortChannelTracking>(t => t.CohortChannelId).OnDelete(Cascade)`, indexes on `StartedAt` and `Source`.

### 4. `DbSet`s

In `src/PBA.Infrastructure/Data/ApplicationDbContext.cs`, after `RetentionRuns`, in the existing `=> Set<T>()` style: `CohortVideos`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`, `CohortVideoSnapshots`, `CohortVideoOutcomes`, `CohortChannelTracking`. Add the same seven `DbSet<T> X { get; }` members to `src/PBA.Application/Common/Interfaces/IAppDbContext.cs`.

### 5. Migration

First confirm that `20261222165524_AddFormatPredictor` is still the newest migration in `src/PBA.Infrastructure/Data/Migrations/`. If a newer one exists, use it as `PreviousMigration` in the test and the script.

```
dotnet ef migrations add AddFormatPredictorTracking --project src/PBA.Infrastructure --startup-project src/PBA.Api --output-dir Data/Migrations
```

Read the generated `Up` before going on. It must contain **only** the seven new tables, their indexes, foreign keys and two check constraints: every FK `onDelete: ReferentialAction.Cascade`; `CohortVideoOutcomes` with a composite primary key; `Title` as `text`; `AgeHours` as `double precision`; `DateOnly` columns as `date`. Any change to an existing table means the model snapshot had drifted: stop and find out why. `Down` must drop exactly the seven tables, children first.

### 6. Production SQL script

```
dotnet ef migrations script 20261222165524_AddFormatPredictor AddFormatPredictorTracking --idempotent --project src/PBA.Infrastructure --startup-project src/PBA.Api --output scripts/migrate-add-format-predictor-tracking.sql
```

This is how slice 1's `scripts/migrate-add-format-predictor.sql` was made: generated, then given a hand-written header. Add an SQL comment header in the same style saying:
- it adds the seven Format Predictor tracking tables, schema only, no data, purely additive;
- it is idempotent, guarded by the migration ID in `__EFMigrationsHistory`;
- it covers **only** `<timestamp>_AddFormatPredictorTracking`, and `scripts/migrate-add-format-predictor.sql` (and the migrations its header names) must already be applied;
- it has not been applied anywhere, and must not be run on the Mac Mini without the owner's go-ahead.

Don't apply it. Open the generated file and check it has one guarded block per statement, all for the new migration ID.

---

## Files

```
src/PBA.Domain/Enums/VideoTrackingStatus.cs                                          (new)
src/PBA.Domain/Enums/ReadingStatus.cs                                                (new)
src/PBA.Domain/Entities/FormatPredictor/CohortVideo.cs                               (new)
src/PBA.Domain/Entities/FormatPredictor/CohortVideoMetadata.cs                       (new)
src/PBA.Domain/Entities/FormatPredictor/CohortVideoFlags.cs                          (new)
src/PBA.Domain/Entities/FormatPredictor/CohortVideoText.cs                           (new)
src/PBA.Domain/Entities/FormatPredictor/CohortVideoSnapshot.cs                       (new)
src/PBA.Domain/Entities/FormatPredictor/CohortVideoOutcome.cs                        (new)
src/PBA.Domain/Entities/FormatPredictor/CohortChannelTracking.cs                     (new)
src/PBA.Infrastructure/Data/Configurations/FormatPredictor/CohortVideo*Configuration.cs (six new)
src/PBA.Infrastructure/Data/Configurations/FormatPredictor/CohortChannelTrackingConfiguration.cs (new)
src/PBA.Infrastructure/Data/ApplicationDbContext.cs                                  (+7 DbSets)
src/PBA.Application/Common/Interfaces/IAppDbContext.cs                               (+7 DbSets)
src/PBA.Infrastructure/Data/Migrations/<ts>_AddFormatPredictorTracking.cs (+ .Designer.cs, updated model snapshot)
scripts/migrate-add-format-predictor-tracking.sql                                    (new, generated + header)
tests/PBA.Application.Tests/FormatPredictor/StoredEnumValuesTests.cs                 (extended)
tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorTrackingPersistenceTests.cs (new)
tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorTrackingMigrationTests.cs   (new)
```

## Done when

- `dotnet build PBA.slnx` passes with warnings as errors.
- With Docker running, every test above passes, and so do the existing `FormatPredictorPersistenceTests`, `FormatPredictorMigrationTests`, channel-analytics persistence tests and `CutoverTests`.
- Until section 15 lands, the **only** failing test is `RetentionCoverageTests.EveryFormatPredictorEntity_HasRetentionRule_WithNonNullableTimestamp` ("Expected 9, Actual 16"), unedited.
- The generated migration contains only the seven tables, their indexes, foreign keys and two check constraints.
- `scripts/migrate-add-format-predictor-tracking.sql` exists with its header and has not been applied anywhere.
