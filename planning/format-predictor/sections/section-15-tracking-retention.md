# Section 15: Tracking retention

## What this section delivers

This section makes the seven slice 3 tables expire on time. It:

1. **Registers the seven tables** in `RetentionRegistry`, each with its retention class and its own non-nullable clock, so `RetentionCoverageTests` goes from "Expected 9, Actual 16" (left red by section 11) to green with the count set to 16.
2. **Extends `RetentionSweeper`** with:
   - next-run deletion of all four raw video tables (`CohortVideoSnapshots`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`) for any video that is `Vanished` or whose channel is `Vanished`;
   - the statistics clock for video snapshots: 30 days unapproved; approved, 36 months while the **video's** `LastConfirmedAt` is within `ConfirmationDays`;
   - the metadata clock for video metadata and flags, and the text clock for video text, which approval never lengthens;
   - the derived clocks for outcomes, video key rows and channel tracking rows, deleted children before parents;
   - per-table isolation, `RetentionTally` counts and the downgrade guard, all unchanged in behaviour.
3. **Adds the tests**: registry pinning, per-table clocks in both approval states, the vanished-video-or-channel test, the unapproved whole-cohort test, the video-keyed approved statistics rule, guard mode, per-table failure and counts.

No new entity, column, migration, option or Application type. `RetentionPolicy`, `RetentionLimits`, `RetentionRule` and `RetentionClass` do not change: `RetentionClass.Text = 4` and its cutoff (`limits.TextDays` minus the margin, approval ignored) already exist and are already tested in `RetentionPolicyTests`.

**Depends on:**
- section 06, for `RetentionRegistry`, `RetentionPolicy`, `RetentionSweeper`, `RetentionTally`, the coverage test and the sweeper tests;
- section 11, for the seven entities, their table names, their cascades and the outcome check constraint.

**Not in this section:**
- writing any video row, setting `Status = Vanished` or `VanishedAt`, the channel vanish: **section 16** (`TrackingStep`, `ChannelVanishRule`, `VideoSettler`);
- refreshing rows before their clocks run out: **section 17** (`ExistenceSweepStep`);
- the collector-level lifecycle test that runs whole tracking passes unapproved (plan point 11): **section 16 or 17**. This section proves the same rule at the retention level against seeded rows.

**Blocks:** section 16. **Build sections 11 and 15 together** (section 11 gap 1): no commit lands between them, because the coverage test is red in between.

---

## Background you need

YouTube's rules let PBA keep raw YouTube data for 30 days unless refreshed. Our own derived results may be kept 36 months once `DerivedMetricsApproved` is set. Retention is what keeps PBA inside that rule. It runs at startup and hourly through `FormatPredictorRetentionService`, whether or not the collector is enabled.

Section 1.1 of the main plan: **one retention class and one clock per table**, and retention deletes **whole rows only**. Slice 3's table (plan point 4, names from section 11):

| Entity / table | Class | Own clock | Rule |
| --- | --- | --- | --- |
| `CohortVideo` / `CohortVideos` | Derived | `FirstSeenAt` | 30 days unapproved, 36 months approved |
| `CohortVideoMetadata` / `CohortVideoMetadata` | Metadata | `RefreshedAt` | 30 days, always |
| `CohortVideoFlags` / `CohortVideoFlags` | Metadata | `RefreshedAt` | 30 days, always |
| `CohortVideoText` / `CohortVideoText` | Text | `RefreshedAt` | 30 days (`TextDays`), always |
| `CohortVideoSnapshot` / `CohortVideoSnapshots` | Statistics | `CapturedAt` | 30 days unapproved; approved 36 months while the video's `LastConfirmedAt` is within `ConfirmationDays` |
| `CohortVideoOutcome` / `CohortVideoOutcomes` | Derived | `SettledAt` | 30 days unapproved, 36 months approved |
| `CohortChannelTracking` / `CohortChannelTracking` | Derived | `StartedAt` | 30 days unapproved, 36 months approved |

Every limit is applied minus `Retention.SafetyMarginDays` (default 1), so with defaults a row goes once its clock is more than **29 days** old. Every video table cascades from `CohortVideos`; `CohortVideos` and `CohortChannelTracking` cascade from `CohortChannels`, all at database level. So a row's **effective** clock is the earlier of its own and its parents'. In real data the parents' clocks are always the earlier ones (`FirstFoundAt <= EnrolledAt <= StartedAt`, `FirstSeenAt <= SettledAt`), so with the default flags an enrolled channel's **whole tree goes 29 days after `CohortChannel.FirstFoundAt`**. That is plan point 11's "a whole-window run deletes its own cohort partway through", and it is correct.

**Vanished means raw data goes at the next hourly run** (plan point 4). When a video is vanished, or its channel is, all four raw video tables lose that video's rows on the next pass, approved or not. The key row (with `LastSeenAt`, `AbsentSince`, `VanishedAt`, `ReappearedAt`), its outcome rows and the channel's tracking row stay: they are Derived, and slice 5 needs them to tell "deleted before day N" from "missing".

### Types from earlier sections (names are fixed; do not redefine)

Section 06, as built (read these files before editing):
- `RetentionRegistry.Rules` (`src/PBA.Application/Features/FormatPredictor/Retention/RetentionRegistry.cs`): `IReadOnlyDictionary<Type, RetentionRule>`, nine entries today.
- `RetentionRule(RetentionClass Class, string TimestampProperty, bool KeptIndefinitely = false)`.
- `RetentionPolicy.CutoffFor(RetentionClass, bool approved, RetentionLimits, DateTimeOffset now)` and `RetentionPolicy.ConfirmationCutoff(RetentionLimits, DateTimeOffset now)`. Rows whose clock is **strictly earlier** than the cutoff are deleted.
- `RetentionSweeper` (`src/PBA.Infrastructure/Services/FormatPredictor/RetentionSweeper.cs`, 143 lines): `SweepAsync` computes `approvedLimits = approved || guardActive`, then calls `DeleteVanishedParentSnapshotsAsync`, `DeleteExpiredStatisticsAsync`, `DeleteStaleMetadataAsync`, `DeleteExpiredDerivedAsync`, `DeleteExpiredOwnAsync`. Every statement goes through private `DeleteAsync<TEntity>(RetentionTally, Func<CancellationToken, Task<int>>, CancellationToken)`, which names the table from the EF model, catches any non-cancellation exception, logs it and calls `tally.Fail(table)`.
- `RetentionTally` (internal): `Add(table, count)` **sums** across statements for one table and creates the key even for 0; `Fail(table)` records a table once.
- The existing channel rules to mirror: the vanished-parent delete `p.Status == CohortStatus.Vanished`, and the approved statistics rule `s.CapturedAt < cutoff || parent LastConfirmedAt == null || parent LastConfirmedAt < confirmedAfter` (a null `LastConfirmedAt` counts as unconfirmed).

Section 11 (fixed names): entities `CohortVideo`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`, `CohortVideoSnapshot`, `CohortVideoOutcome`, `CohortChannelTracking` in `PBA.Domain.Entities.FormatPredictor`; `DbSet`s `CohortVideos`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`, `CohortVideoSnapshots`, `CohortVideoOutcomes`, `CohortChannelTracking`; `VideoTrackingStatus { Tracking = 0, Finished = 1, Vanished = 2 }`; `ReadingStatus { OnTime = 0, Late = 1, Missing = 2 }`; outcome key `(CohortVideoId, Day)`; check constraint `CK_CohortVideoOutcomes_MissingHasNoReading` (age and all three `ReachedLevelN` null exactly when `Status = Missing`); `CK_CohortVideos_FixtureIdPrefix`.

Test infrastructure (section 06): `RetentionSweeperTests` (324 lines, class fixture `ChannelAnalyticsDbFixture`, real Postgres), `RetentionTestData` (builders, `TruncateAsync`, `Options`), `FailingDeleteInterceptor(string table)` (throws on a statement starting `DELETE FROM "<table>"`, counts `Fired`), `TestClock`, `TestOptionsMonitor<T>`.

---

## Plan gaps resolved in this section

1. **Approved video statistics are keyed on the video, not the channel.** Plan point 4 says "while the video's `LastConfirmedAt` is within 30 days". **Resolution:** the approved predicate reads only `CohortVideo.LastConfirmedAt`; the channel's `LastConfirmedAt` plays no part (channel snapshots keep their own channel-keyed rule). A null video `LastConfirmedAt` counts as unconfirmed, as for channels.

2. **Contract for sections 16 and 17 (the null rule depends on it).** Every save that adds a `CohortVideoSnapshot` also sets that video's `LastConfirmedAt` to the read time (tracking's daily reads and the sweep's reads alike), and every confirm check that returns the video sets it too (plan point 8). Without this, approved retention deletes a fresh snapshot on the next hourly run. Section 16 should have a test that a snapshot save leaves `LastConfirmedAt` equal to `CapturedAt`.

3. **What "vanished" means to retention.** **Resolution:** a video's raw rows go when `CohortVideo.Status == VideoTrackingStatus.Vanished` **or** its channel's `Status == CohortStatus.Vanished`. Status, not `VanishedAt`, mirrors the existing channel predicate. The channel branch covers a channel whose videos were not (or not yet) marked, so no path can leave raw rows behind a vanished channel.

4. **Vanish deletes ignore approval and the guard**, as the existing channel-snapshot vanish delete does. The guard holds only approval-dependent clocks; it never holds raw data of something gone from public view.

5. **One statement per rule, counts summed per table.** The vanish delete and the clock delete for a table are separate statements, each through `DeleteAsync<T>`. `RetentionTally.Add` sums them; a failure in either marks the table failed once. No combined `OR` predicate, so each rule is visible and testable alone.

6. **Delete order inside a pass** (fixed, pinned by a counting test):
   1. vanished raw: `CohortChannelSnapshots` (existing), then `CohortVideoSnapshots`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`;
   2. statistics: `CohortChannelSnapshots` (existing), then `CohortVideoSnapshots`;
   3. metadata: `CohortChannelMetadata` (existing), then `CohortVideoMetadata`, `CohortVideoFlags`;
   4. text: `CohortVideoText`;
   5. derived, children before parents: `DiscoveryHits`, `DiscoveryRuns`, `EnrolmentDecisions` (existing), then `CohortVideoOutcomes`, `CohortVideos`, `CohortChannelTracking`, then `CohortChannels` (existing, last);
   6. own tables (unchanged).

   Children go first so each row is counted under its own table. Rows removed by a database cascade are not counted, as today.

7. **Own clocks are tested in isolation.** Because parents' clocks are always earlier in real data, a test that proves a child's own clock must give the child an old clock under a young parent. The tests do that deliberately, with a comment saying so.

8. **The plan's `Tracking_Unapproved_CohortDeletedOnTime`** (3.5) is a collector-level test and stays with section 16 or 17. This section adds the retention-level proof, `Sweep_Unapproved_EnrolledCohortTree_DeletedAtFirstFoundPlus29Days`, which pins the rule that test depends on.

9. **The sweeper stays one file.** Estimate: 143 lines today plus about 90 (one `VanishedVideoIds` query, four vanish statements, one statistics method, two metadata statements, one text method, three derived statements, doc lines) gives about 235 lines, well under 400. Fallback only if it passes 350 lines: move the video methods into `public sealed partial class RetentionSweeper` in `src/PBA.Infrastructure/Services/FormatPredictor/RetentionSweeper.Videos.cs` and mark the main file `partial`. No new class.

10. **Existing tests that change.** `RetentionCoverageTests` count 9 to 16. `Sweep_RecordsDeletedCountsPerTable` asserts an exact dictionary and that its keys equal every non-indefinite registry table, so it gains the seven tables with seeded expired rows (it is the completeness check that every registered table has at least one delete statement). `RetentionTestData.TruncateAsync` lists the seven tables explicitly (they would be reached through `CASCADE` anyway; listing them removes the doubt).

---

## Tests first

Conventions: xUnit 2.9.3, `Method_Scenario_ExpectedResult`, Arrange-Act-Assert. Real Postgres through `ChannelAnalyticsDbFixture`, failing (not skipping) without Docker. `Now = 2026-07-15 12:00 UTC`, `Minute = 1 minute`, all instants UTC. Boundaries with defaults: `Expired30 = Now.AddDays(-29) - Minute`, `Kept30 = Now.AddDays(-29) + Minute`; approved `ExpiredApproved = Now.AddMonths(-36).AddDays(1) - Minute`, `KeptApproved = ... + Minute`.

### 1. `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionTestData.cs` (extend)

- `TruncateAsync`: add `"CohortVideoOutcomes", "CohortVideoSnapshots", "CohortVideoText", "CohortVideoFlags", "CohortVideoMetadata", "CohortVideos", "CohortChannelTracking"` to the list.
- `Options(bool approved = false, bool confirmRevoked = false, FormatPredictorRetentionOptions? retention = null)`: sets `Retention = retention ?? new()`. Existing callers are unchanged.
- New builders, every `Source` copied from the parent:
  - `Video(CohortChannel channel, DateTimeOffset firstSeenAt, VideoTrackingStatus status = VideoTrackingStatus.Tracking, DateTimeOffset? lastConfirmedAt = null)`: `VideoId = $"{(channel.Source == DataSource.Fixture ? "FIXTURE_" : "")}v{Guid.NewGuid():N}"` (prefix rule as in `Channel`, so `CK_CohortVideos_FixtureIdPrefix` passes), `SettleBy = firstSeenAt.AddDays(16)`, `EarlySettleBy = firstSeenAt.AddDays(9)`. Tests set `VanishedAt`, `AbsentSince`, `LastSeenAt` on the returned object.
  - `VideoMetadata(CohortVideo video, DateTimeOffset refreshedAt)`: `PublishedAt = video.FirstSeenAt.AddHours(-1)`, `DurationSeconds = 120`.
  - `VideoFlags(CohortVideo video, DateTimeOffset refreshedAt)`: `MadeForKids = false`, `CategoryId = "22"`.
  - `VideoText(CohortVideo video, DateTimeOffset refreshedAt)`: `Title = "Fixture title"`.
  - `VideoSnapshot(CohortVideo video, DateTimeOffset capturedAt)`: `CapturedOn = DateOnly.FromDateTime(capturedAt.UtcDateTime)`, `Views = 1000`, `Likes = 10`, `Comments = 1`. Two snapshots of one video need different days (unique index).
  - `Outcome(CohortVideo video, int day, DateTimeOffset settledAt, ReadingStatus status = ReadingStatus.OnTime)`: `DueAt = settledAt`; levels 1,000 / 10,000 / 100,000; for `Missing` `AgeHours` and all `ReachedLevelN` null, otherwise `AgeHours = day * 24.0` and flags `true, false, false` (satisfies `CK_CohortVideoOutcomes_MissingHasNoReading`).
  - `Tracking(CohortChannel channel, DateTimeOffset startedAt)`: counters 0.
  - `Tree(CohortVideo video, DateTimeOffset at)`: returns `object[]` of one metadata, flags, text, snapshot and day-7 outcome for `video`, all at `at`. Used to seed a full raw-plus-derived set in one line. In an approved test, any non-vanished video given a `Tree` needs a recent `LastConfirmedAt`, or the video-keyed statistics rule deletes its snapshot.

Keep the file under 200 lines.

### 2. `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionCoverageTests.cs` (change)

- `EveryFormatPredictorEntity_HasRetentionRule_WithNonNullableTimestamp`: `Assert.Equal(16, entities.Count)`. Nothing else changes.
- **New** `RetentionRegistry_TrackingTables_PinClassAndClock`: a `[Theory]` with seven `[InlineData(typeof(CohortVideo), RetentionClass.Derived, nameof(CohortVideo.FirstSeenAt))]`-style rows matching the table in Background (metadata and flags `Metadata`/`RefreshedAt`, text `Text`/`RefreshedAt`, snapshot `Statistics`/`CapturedAt`, outcome `Derived`/`SettledAt`, tracking `Derived`/`StartedAt`). Asserts the registry rule's `Class` and `TimestampProperty` equal the row and `KeptIndefinitely` is false. Changing a class (say Text to Metadata) fails here.

### 3. `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionSweeperTests.cs` (change one test)

`Sweep_RecordsDeletedCountsPerTable`: additionally seed, under the existing `young` channel, a young video `kept = Video(young, Now.AddDays(-1), lastConfirmedAt: Now)` with expired children: `VideoSnapshot(kept, expired)`, `VideoMetadata(kept, expired)`, `VideoFlags(kept, expired)`, `VideoText(kept, expired)`, `Outcome(kept, 7, expired)`; plus a childless `Video(young, expired)`; and a second young channel `tracked = Channel(format.Id, Now.AddDays(-1))`, bound to a variable and passed to `SeedAsync` together with `Tracking(tracked, expired)` (seeding the tracking row alone fails its foreign key). Add to the expected dictionary: `CohortVideoSnapshots = 1, CohortVideoMetadata = 1, CohortVideoFlags = 1, CohortVideoText = 1, CohortVideoOutcomes = 1, CohortVideos = 1, CohortChannelTracking = 1`. The second assertion (keys equal the registry) is unchanged and now covers 15 tables. The file stays under 345 lines.

### 4. `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingRetentionSweeperTests.cs` (new)

`public class TrackingRetentionSweeperTests(ChannelAnalyticsDbFixture fixture) : IClassFixture<ChannelAnalyticsDbFixture>, IAsyncLifetime`. Own copies of `InitializeAsync` (truncate), `SeedAsync`, `SweepAsync(approved, confirmRevoked, at, context, retention)` and `IdsAsync<T>`, plus `OutcomeKeysAsync()` returning `HashSet<(Guid VideoId, int Day)>` and `VideoAsync(Guid id)` (no-tracking read). One shared arrange helper `SeedLiveChannelAsync()` returns a format and an enrolled channel with `FirstFoundAt = Now.AddDays(-2)`, `LastConfirmedAt = Now`, so a young parent never cascades a child under test (gap 7). Keep the file under 400 lines; if it grows past that, move tests 4.8 and 4.9 into `TrackingRetentionVanishTests.cs` with their own helper copies.

**Clocks**

1. **`Sweep_VideoMetadataFlagsText_DeletedAt29Days_ApprovalNeverLengthens`** `[Theory]` over `approved` false and true. One live channel, two young videos. Video A gets metadata, flags and text at `Expired30`; video B at `Kept30`. Only B's three rows remain; both key rows remain.
2. **`Sweep_VideoText_UsesTextDays_NotMetadataDays`**: `retention: new() { TextDays = 20 }`. A video's text and metadata both at `Now.AddDays(-19) - Minute`. Text is gone; metadata stays. Proves the text statement uses `RetentionClass.Text`.
3. **`Sweep_VideoStatisticsUnapproved_DeletedAt29Days_KeptJustBefore`**: two confirmed young videos, one snapshot at `Expired30` on the first and one at `Kept30` on the second (two minutes apart is the same `CapturedOn`, so one video cannot hold both). Only the `Kept30` snapshot remains.
4. **`Sweep_VideoStatisticsApproved_KeyedOnVideoConfirmation`** (approved):
   - channel `LastConfirmedAt = Now.AddDays(-40)` (stale), video `keptByVideo` with `LastConfirmedAt = Now.AddDays(-2)`, snapshot at `Now.AddDays(-60)`: **kept** (a stale channel does not delete it);
   - second channel `LastConfirmedAt = Now` (fresh), videos `stale` (`LastConfirmedAt = Expired30`), `never` (null) and `fresh` (`Kept30`), each with a snapshot at `Now.AddDays(-10)`: only `fresh`'s remains;
   - all four videos' metadata (at `Now`) remain: the statistics rule touches only snapshots.
   Both channels have `FirstFoundAt = Now.AddDays(-70)` and are enrolled.
5. **`Sweep_VideoStatisticsApproved_PastApprovedMonths_Deleted`**: two confirmed videos, a snapshot at `ExpiredApproved` on one and at `KeptApproved` on the other (same-day rule as test 3); only the latter remains.
6. **`Sweep_OutcomeVideoAndTracking_EachDeletedOnOwnDerivedClock`** `[Theory]` over `approved`; `old = approved ? ExpiredApproved : Expired30`, `young = approved ? KeptApproved : Kept30`. Seed under the live channel: video `oldVideo` (`FirstSeenAt = old`, with a young `Tree`); video `youngVideo` (`FirstSeenAt = Now`) with outcome day 7 at `old` and day 14 at `young`; a second live channel with `Tracking(old)` and a third with `Tracking(young)`. After the sweep: `oldVideo` and its whole tree are gone; `youngVideo` remains with only its day-14 outcome; the old tracking row is gone and its channel remains; the young tracking row remains. `DeletedByTable["CohortVideos"] == 1`, `["CohortVideoOutcomes"] == 1`, `["CohortChannelTracking"] == 1`.
7. **`Sweep_DerivedChildrenBeforeParents_EachCountedUnderOwnTable`** (unapproved): an old channel (`FirstFoundAt = Expired30`) with `Tracking(Expired30)` and a video (`FirstSeenAt = Expired30`) whose day-7 outcome has `SettledAt = Expired30`. Everything is gone, and `DeletedByTable` shows `CohortVideoOutcomes = 1`, `CohortVideos = 1`, `CohortChannelTracking = 1`, `CohortChannels = 1`. Reversing the order would cascade the children and count them 0.

**Vanished**

8. **`Retention_VanishedVideoOrChannel_AllRawRowsGoNextRun_OutcomeStays`** `[Theory]` over `approved`. All rows are minutes old, so only the vanish rule can delete them.
   - Live enrolled channel A with `Tracking(Now.AddDays(-1))`: video `gone` (`Status = Vanished`, `VanishedAt = Now.AddHours(-1)`, `AbsentSince = Now.AddDays(-2)`, `LastSeenAt = Now.AddDays(-3)`) and video `alive` (`Tracking`, `lastConfirmedAt: Now`, so the approved statistics rule keeps its snapshots); both get a full `Tree` plus a second snapshot a day earlier, and `gone` also gets a day-14 `Missing` outcome.
   - Channel B with `Status = CohortStatus.Vanished`, its own `Snapshot` and `Tracking`, and video `orphan` still `Status = Tracking` with a full `Tree` (tests the channel branch alone, gap 3).
   - Sweep at `Now`. Assert: snapshots, metadata, flags and text of `gone` and `orphan` are gone in all four tables; `alive`'s are all present (non-vacuous); B's channel snapshot is gone; the key rows of all three videos remain; `gone`'s `VanishedAt`, `AbsentSince` and `LastSeenAt` read back equal to the seeded values; outcome keys of `gone` (7 and 14) and `orphan` (7) remain; both tracking rows and both channel rows remain. Counts: `CohortVideoSnapshots == 3`, `CohortVideoMetadata == 2`, `CohortVideoFlags == 2`, `CohortVideoText == 2`.
9. **`Sweep_Unapproved_EnrolledCohortTree_DeletedAtFirstFoundPlus29Days`**: two enrolled channels, `doomed` with `FirstFoundAt = Expired30` and `control` with `FirstFoundAt = Kept30`, each with `EnrolledAt` a day after `FirstFoundAt`, `Tracking(Now.AddDays(-27))`, and one video (`FirstSeenAt = Now.AddDays(-3)`, confirmed `Now`) with a full `Tree` at `Now.AddHours(-1)` plus a day-14 outcome. Unapproved sweep: every row of `doomed`'s tree is gone from all seven tables plus `CohortChannels`, though every child is young; `control`'s tree is intact. Assert by IDs, not counts (cascaded rows are not counted).
10. **`Sweep_Approved_EnrolledCohortTree_KeptPast30Days`**: the control for 9. Same seed with `doomed`'s `FirstFoundAt = Now.AddDays(-60)`, approved sweep: both trees intact.

**Guard, isolation, counts**

11. **`Sweep_GuardActive_VideoRowsHeldAtApprovedLimits_RawClocksAndVanishStillApply`**: seed `CompletedRun(Now.AddHours(-1), approvedAtRun: true)`; sweep unapproved without `confirmRevoked`. An enrolled channel (`FirstFoundAt = Now.AddDays(-70)`, confirmed) with `Tracking(Now.AddDays(-65))`, a video (`FirstSeenAt = Now.AddDays(-60)`, `LastConfirmedAt = Now.AddDays(-2)`) with a snapshot at `Now.AddDays(-60)`, a day-14 outcome at `Now.AddDays(-45)`, metadata and text at `Now.AddDays(-40)`; and a vanished video with a fresh snapshot. Assert: `run.ApprovalDependentDeletesSkipped`; the 60-day snapshot, outcome, video and tracking rows survive; metadata and text are gone; the vanished video's snapshot is gone.
12. **`Sweep_OneVideoTableFails_OthersSwept_FailedTablesRecorded`**: context built with `FailingDeleteInterceptor("CohortVideoFlags")` (as the existing isolation test does). Seed a vanished video with a full `Tree`, and a live video with flags, metadata and text at `Now.AddDays(-40)`. Assert: `interceptor.Fired == 2` (vanish statement and clock statement); `run.FailedTables` equals `["CohortVideoFlags"]`; both videos' flags remain; their metadata, text and the vanished video's snapshot are gone; `run.CompletedAt` is set; `run.DeletedByTable["CohortVideoMetadata"] == 2`.

---

## Implementation

### 1. `src/PBA.Application/Features/FormatPredictor/Retention/RetentionRegistry.cs`

Add seven entries after `CohortChannelSnapshot`, grouped key row first:

```
[typeof(CohortVideo)] = new(RetentionClass.Derived, nameof(CohortVideo.FirstSeenAt)),
[typeof(CohortVideoOutcome)] = new(RetentionClass.Derived, nameof(CohortVideoOutcome.SettledAt)),
[typeof(CohortChannelTracking)] = new(RetentionClass.Derived, nameof(CohortChannelTracking.StartedAt)),
[typeof(CohortVideoMetadata)] = new(RetentionClass.Metadata, nameof(CohortVideoMetadata.RefreshedAt)),
[typeof(CohortVideoFlags)] = new(RetentionClass.Metadata, nameof(CohortVideoFlags.RefreshedAt)),
[typeof(CohortVideoText)] = new(RetentionClass.Text, nameof(CohortVideoText.RefreshedAt)),
[typeof(CohortVideoSnapshot)] = new(RetentionClass.Statistics, nameof(CohortVideoSnapshot.CapturedAt)),
```

### 2. `src/PBA.Infrastructure/Services/FormatPredictor/RetentionSweeper.cs`

`SweepAsync` keeps its shape. The call sequence becomes (gap 6):

```
await DeleteVanishedRawAsync(tally, ct);
await DeleteExpiredStatisticsAsync(tally, approvedLimits, limits, now, ct);
await DeleteStaleMetadataAsync(tally, limits, now, ct);
await DeleteStaleTextAsync(tally, limits, now, ct);
await DeleteExpiredDerivedAsync(tally, approvedLimits, limits, now, ct);
await DeleteExpiredOwnAsync(tally, limits, now, ct);
```

Methods (signatures and predicates; each statement goes through the existing `DeleteAsync<T>`):

- **`IQueryable<Guid> VanishedVideoIds()`** (private): `db.CohortVideos.Where(v => v.Status == VideoTrackingStatus.Vanished || db.CohortChannels.Any(p => p.Id == v.CohortChannelId && p.Status == CohortStatus.Vanished)).Select(v => v.Id)`. Assign it to a local before use (`var vanished = VanishedVideoIds();`) and use `vanished.Contains(x.CohortVideoId)` in each lambda, so EF inlines it as an `IN (subquery)` inside one `DELETE` statement. Calling the method inside the lambda would not translate.
- **`DeleteVanishedRawAsync(RetentionTally tally, CancellationToken ct)`**: replaces `DeleteVanishedParentSnapshotsAsync` (renamed, not kept alongside). The existing channel-snapshot statement first, then four statements: `CohortVideoSnapshots`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`, each `Where(x => vanished.Contains(x.CohortVideoId)).ExecuteDeleteAsync(c)`. Comment: runs in guard mode and in both approval states; key rows, outcomes and tracking rows are Derived and stay.
- **`DeleteExpiredStatisticsAsync`**: keep the channel statement as is; add a second statement for video snapshots with the same `cutoff` and `confirmedAfter`:
  - approved: `s.CapturedAt < cutoff || db.CohortVideos.Any(v => v.Id == s.CohortVideoId && (v.LastConfirmedAt == null || v.LastConfirmedAt < confirmedAfter))`;
  - unapproved: `s.CapturedAt < cutoff`.
  If this method passes 50 lines, split the video half into `DeleteExpiredVideoStatisticsAsync` with the same parameters.
  Update the comment: approved statistics need their **own parent** (channel for channel snapshots, video for video snapshots) re-confirmed within `ConfirmationDays`; null counts as unconfirmed because every save that writes a snapshot also sets the parent's `LastConfirmedAt` (gap 2).
- **`DeleteStaleMetadataAsync`**: after the channel statement, `CohortVideoMetadata` and `CohortVideoFlags` with `m.RefreshedAt < cutoff` (cutoff unchanged: `Metadata`, `approved: false`).
- **`DeleteStaleTextAsync(RetentionTally tally, RetentionLimits limits, DateTimeOffset now, CancellationToken ct)`** (new): `cutoff = RetentionPolicy.CutoffFor(RetentionClass.Text, approved: false, limits, now)`; `CohortVideoText.Where(t => t.RefreshedAt < cutoff)`. Comment: approval never lengthens the text clock.
- **`DeleteExpiredDerivedAsync`**: after `EnrolmentDecisions` and before `CohortChannels`, in this order: `CohortVideoOutcomes` (`o.SettledAt < cutoff`), `CohortVideos` (`v.FirstSeenAt < cutoff`), `CohortChannelTracking` (`t.StartedAt < cutoff`). The existing comment ("children before key rows; cascaded children are not counted") stays.
- **Class summary**: add one sentence after the existing first paragraph: "A vanished video's raw rows, and a vanished channel's videos' raw rows, go at the next run whatever the approval state." The guard paragraph is unchanged; the guard logic itself is not touched.

Add `using` nothing new beyond what is there (`PBA.Domain.Entities.FormatPredictor`, `PBA.Domain.Enums` already imported). Expected size about 235 lines (gap 9).

### 3. `src/PBA.Infrastructure/Configuration/FormatPredictorRetentionOptions.cs`

Doc comments only:
- `ConfirmationDays`: "Approved statistics survive only while their parent (the channel for channel snapshots, the video for video snapshots) was confirmed within this window."
- `TextDays`: "Text rows (video titles). Always 30; approval never lengthens it."

---

## Files

| Action | Path |
| --- | --- |
| Modify | `src/PBA.Application/Features/FormatPredictor/Retention/RetentionRegistry.cs` (+7 rules) |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/RetentionSweeper.cs` (vanish, clocks, order) |
| Modify | `src/PBA.Infrastructure/Configuration/FormatPredictorRetentionOptions.cs` (doc comments) |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionTestData.cs` (truncate list, `Options` param, 8 builders) |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionCoverageTests.cs` (count 16, pinning theory) |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/RetentionSweeperTests.cs` (`Sweep_RecordsDeletedCountsPerTable` only) |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingRetentionSweeperTests.cs` |
| Create only if the sweeper passes 350 lines | `src/PBA.Infrastructure/Services/FormatPredictor/RetentionSweeper.Videos.cs` (partial) |
| Create only if the new test file passes 400 lines | `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingRetentionVanishTests.cs` |

Unchanged on purpose: `RetentionPolicy`, `RetentionLimits`, `RetentionRule`, `RetentionClass`, `RetentionTally`, `RetentionHealth`, `FormatPredictorRetentionService`, `RetentionPolicyTests`.

## Done when

- [ ] Sections 11 and 15 are committed together; `dotnet build PBA.slnx` is clean with warnings as errors.
- [ ] `RetentionCoverageTests` passes with 16 entities, and the pinning theory passes for all seven tables.
- [ ] Every test in `TrackingRetentionSweeperTests` passes, and every existing test in `RetentionSweeperTests`, `RetentionHealthTests`, `FormatPredictorRetentionServiceTests` and `RetentionPolicyTests` still passes.
- [ ] `Sweep_RecordsDeletedCountsPerTable` lists all 15 non-indefinite tables, each with a count above zero for the seeded rows.
- [ ] `RetentionSweeper.cs` is under 400 lines, each method under 50, and every new statement goes through `DeleteAsync<T>`.
