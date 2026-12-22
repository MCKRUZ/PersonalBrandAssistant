# Section 14: Reading rules (pure)

## What this section delivers

This section holds the pure rules that turn a video's stored readings into slice 3's derived results. Everything is static and deterministic, lives in `PBA.Application`, and has no clock, database or API access.

1. **`DayReading.Resolve`**: a single rule covering both day 7 and day 14, parameterised by the day. It returns "not yet" (null), or a `ReadingResult` with status `OnTime`, `Late` or `Missing`, plus the chosen reading and its real age in hours.
2. **`DayReading.Deadline`**: the instant after which a day can no longer be read. Section 16 uses it for `SettleBy` and for the deadline settle pass, so both use the same arithmetic as `Resolve`.
3. **`ReadingResult`** and **`ViewReading`**: the rule's output and input records.
4. **`ViewLevels.Reached`**: computes the yes/no level flags from the chosen reading's views.
5. **`ViewCountEpoch.Classify`** and **`EpochClassification`**: the view-count epoch at publish time, and whether the window up to day N touched a boundary day.
6. **`LikelyShortRule.IsLikelyShort`**: the duration-based Short guess, which is null when the duration is unknown.

All tests are table-driven xUnit theories, plus a few facts for cases that need absolute instants.

**Depends on:**
- section 11 for the `ReadingStatus` enum;
- section 12 for the `TrackingThresholds` record. Callers take the day, tolerance, levels, epochs and Short cutoff from it.

**Blocks:** section 16 (`VideoSettler`, `TrackingStep`), which calls every rule here and maps the results onto `CohortVideoOutcome` and `CohortVideo.LikelyShort`.

**Parallel with:** sections 13 and 15. This section touches no file they touch.

---

## Background you need

PBA's Format Predictor follows a fair sample of new YouTube channels. In slice 3 it reads each new video's views once per quota day until the video's day-14 result is settled. It then stores **our own judgement** (status, age and level flags), never YouTube's view count, in `CohortVideoOutcome`. There is one row per video per reading day, keyed by (video, day) with day 7 or day 14. Each row is written once, when its day resolves, and is never changed. Slice 3 runs only on synthetic `FIXTURE_` data.

**Owner decision Q9 (2026-12-22), the day-14 rule:**
- Use the first reading taken at least 14 days after publishing.
- If it is 15 to 16 days old, keep it, record its real age and mark it late.
- If no reading lands by exactly 16 days, the result is missing.
- Missing results are counted and shown, never dropped.

**Q11 (still open):** day 7 uses the same rule shifted: on time from 7 to 8 days, late from 8 to 9, missing past 9. Because the tolerance is a parameter, a different owner answer (for example, 1 day at day 7) would be a configuration change, not a code change.

**What the rule means in practice** (plan, owner-decision table):
- The collector reads at a roughly fixed time of day, so a video's first reading at or past day 14 lands at 14 days plus that time-of-day offset. That reading is on time.
- One skipped day makes the reading late, and two skipped days make the result missing.
- A daylight-saving change can make a reading late with no outage at all. The test in this section proves that case.

**How a day resolves** (section 16 owns the mechanics; listed so you know what callers pass in):
- **By a reading.** The save that adds the first reading at or past day N calls `Resolve` with stored readings **plus** the unsaved one, so the input list has no guaranteed order.
- **By its deadline.** A settle pass at the end of each tracking run calls `Resolve` with the stored readings and `now`. When that returns `Missing`, it writes the row.
- **After the publish time changes.** `SettleBy` is first computed from the uploads-page publish time. When `batchGetStats` returns its own publish time, that time wins and `SettleBy` is recomputed. `Resolve` always uses whatever publish time it is given.

**Vanishing is not a reading status.** A video deleted before day N simply has no readings after its deletion. Its day-N row resolves `Missing` at the deadline like any other. Slice 5, not this section, then tells "deleted before day N" apart from "missing" using facts on the `CohortVideo` key row: `VanishedAt` is set **and** `AbsentSince <= publish + N days`. Do not add a vanished case, parameter or status here.

**Level flags.** The outcome row stores one flag per configured level (defaults 1,000, 10,000 and 100,000) together with the levels themselves, so a later config change can't silently change what stored flags mean. The flags are null when the status is `Missing`.

**View-count epochs** (plan point 13). YouTube changed how views are counted on 2025-03-31, 2026-08-27 and 2026-11-16. Each date means 00:00 UTC on that day. YouTube gives dates, not times, so the change could have happened at any moment of that day. A window that **touches** a boundary day therefore counts as crossing it.

**Likely Short** (plan point 12). Since 15 October 2024, a Short is a vertical or square video up to 3 minutes long. The API gives duration but not shape, so `LikelyShort` means duration ≤ `LikelyShortMaxSeconds` (default 180). It is a guess, and the plan calls it one.

### Types from earlier sections (names are fixed; do not redefine)

`ReadingStatus` in `PBA.Domain.Enums` (section 11), stored as int:

| Member | Value |
| --- | --- |
| `OnTime` | 0 |
| `Late` | 1 |
| `Missing` | 2 |

There is deliberately no `Pending` and no `Vanished` member. Section 11 pins these values in `StoredEnumValuesTests`.

`TrackingThresholds` in `PBA.Application.Features.FormatPredictor.Tracking` (section 12, file `src/PBA.Application/Features/FormatPredictor/Tracking/TrackingThresholds.cs`). This section relies on this exact shape, and section 12 must match it:

```csharp
public sealed record TrackingThresholds(
    int ObservationDays, int UploadsGraceDays, int EarlyReadingDay, int ReadingDay, int LateToleranceDays,
    int LikelyShortMaxSeconds, int VanishAfterMisses, int MinHoursBetweenMisses, int ExistenceRecheckDays,
    IReadOnlyList<DateOnly> ViewCountEpochs, IReadOnlyList<long> Levels);
```

Section 12's validator guarantees:
- `EarlyReadingDay` and `ReadingDay` are at least 1, and `LateToleranceDays` is at least 1;
- `ViewCountEpochs` is sorted ascending and distinct;
- `Levels` is ascending and has exactly three entries.

The rules here rely on these guarantees and do not re-check them. Internal code trusts validated config.

Existing conventions to copy:
- `EnrolmentThresholds` and `EnrolmentRules` in `src/PBA.Application/Features/FormatPredictor/Enrolment/` show the static-class and record pattern;
- `tests/PBA.Application.Tests/FormatPredictor/EnrolmentRulesTests.cs` shows the `TheoryData` / `MemberData` style, with a case-name string as the first argument.

---

## Plan gaps resolved in this section

Each item below changes what you build. The decisions are final for this section.

1. **"Not yet" is `null`, not an enum value or a flag.** `Resolve` returns `ReadingResult?`. This copies `EnrolmentVerdict.Outcome?`: nothing can store a not-yet result by mistake, and `ReadingStatus` keeps its three pinned values.

2. **Exact boundaries.** Ages are exact `TimeSpan`s (`reading.CapturedAt - publishedAt`). Ages are **never** truncated to whole days: `EnrolmentRules.WholeDays` would turn "16 days plus 1 tick" into 16 and wrongly accept it. With day N and tolerance T:
   - **OnTime:** age in `[N days, N+1 days)`;
   - **Late:** age in `[N+1 days, N+T days]`. Exactly 16 days is late, because Q9 says "no reading by 16 days" is missing, so a reading *at* 16 days counts;
   - **Missing:** the first reading at or past N days is older than N+T days, **or** there is no reading at or past N days and `now >= publishedAt + (N+T) days`;
   - otherwise **not yet**.

   Readings are checked **before** the deadline. So a reading captured at exactly the deadline is `Late` even when `now` equals the deadline. When the first qualifying reading is past the tolerance, the result is `Missing` whatever `now` is, because no later reading can qualify. That covers a video first found after its deadline.

3. **One deadline function.** `DayReading.Deadline(publishedAt, day, lateToleranceDays)` returns `publishedAt + (day + lateToleranceDays) days`. `Resolve` uses it internally. Section 16 must use it to compute `SettleBy` (`Deadline(publish, ReadingDay, LateToleranceDays)`) and to pick videos for the settle pass, so the two can never disagree.

4. **Input order is not trusted.** Section 16 passes stored readings plus an unsaved one, so `Resolve` picks the reading with the **minimum `CapturedAt`** among those with age ≥ N days, whatever the list order. Ties can't occur, because the unique snapshot index allows one reading per quota day.

5. **Input record.** The plan names no input type. **Resolution:** `ViewReading(DateTimeOffset CapturedAt, long Views)`, a new file. Section 16 builds it from `CohortVideoSnapshot.CapturedAt` and `Views`, never from `CapturedOn`.

6. **Age unit.** `ReadingResult.AgeHours` is a `double` equal to `TimeSpan.TotalHours`, unrounded. Section 11's outcome age column is expected to be `double precision`. If section 11 chose another numeric type, the conversion belongs in section 16's mapping, not here.

7. **Where level flags are computed.** The plan lists no file for them. **Resolution:** a separate static `ViewLevels.Reached(long views, IReadOnlyList<long> levels)` returns one flag per level, in the levels' order, with `views >= level`, so exactly 10,000 reaches 10,000. `Resolve` stays about timing only. Section 16 calls `Reached` on `result.Reading!.Views` for `OnTime` and `Late`, stores null flags for `Missing`, and stores the levels alongside.

8. **Epoch result shape.** `ViewCountEpoch.Classify` returns `EpochClassification(DateOnly? EpochStartedOn, bool CrossedEpochChange)`, a new file. Section 11 stores exactly these two values on the outcome row.
   - `EpochStartedOn` is the latest boundary date whose 00:00 UTC instant is at or before `publishedAt`, or null when the video predates every boundary. A date, not a position in the list, so inserting an earlier date into the config later can't change what a stored row means.
   - `CrossedEpochChange` is true when some boundary date D satisfies `UtcDate(publishedAt) <= D <= UtcDate(publishedAt + day days)`. Dates are taken from `UtcDateTime`, never from the offset's local date.

9. **A zero duration is unknown.** YouTube reports `P0D` for live and upcoming broadcasts (Moderate confidence; slice 6 confirms against the live API). Calling those Shorts would be wrong, so `IsLikelyShort` returns null for `durationSeconds is null or <= 0`, and `duration <= maxSeconds` otherwise.

10. **"Vanished before 14" from plan 3.5** is kept as a table case, reframed for revision 5: readings stop at day 10, and the result is `Missing` once the deadline passes and not yet before it. `Resolve` has no knowledge of vanishing.

---

## Tests first

Conventions:
- xUnit 2.9.3, Arrange-Act-Assert, names in `Method_Scenario_Result` form. The `DayReading_Resolve_` prefix matches plan 3.5's `DayReading_Resolve_*`.
- Use `TheoryData` / `MemberData` with a case-name string first, as `EnrolmentRulesTests` does. `InlineData` can't carry `DateTimeOffset` or `TimeSpan`. That file already uses non-serializable `TheoryData` arguments with warnings-as-errors, so the same pattern compiles here.
- Every instant is a UTC literal (`TimeSpan.Zero` offset). `DateTimeOffset` subtraction compares instants, so neither daylight saving nor offsets can shift an age. The daylight-saving test pins this explicitly.
- No clock and no `TestClock`: `now` is always a parameter.
- Namespace `PBA.Application.Tests.FormatPredictor`.

### 1. `tests/PBA.Application.Tests/FormatPredictor/DayReadingTests.cs`

Fixed publish time `P = 2027-01-04T15:00:00Z` and tolerance 2 unless stated. Helpers:
- `D(int days, int hours = 0, int minutes = 0)` returns a `TimeSpan`;
- `Tick = TimeSpan.FromTicks(1)`;
- `Readings(params TimeSpan[] ages)` builds `ViewReading(P + age, views)`, with `views = (long)age.TotalMinutes` so every reading is identifiable.

Each table row has the form `(string name, TimeSpan[] readingAges, TimeSpan nowAge, ReadingStatus? expected, TimeSpan? chosenAge)`. The assertions are:
- `expected == null` means `Resolve` returns null;
- otherwise `Status == expected`;
- for `OnTime` and `Late`: `Reading.CapturedAt == P + chosenAge`, `Reading.Views` matches it, and `AgeHours == chosenAge.TotalHours`;
- for `Missing`: `Reading` and `AgeHours` are both null.

- **`DayReading_Resolve_Day14Table_MatchesOwnerRuleQ9`** (day 14):

| Case | Reading ages | now age | Expected | Chosen age |
| --- | --- | --- | --- | --- |
| exactly 14 days | 13d, 14d | 14d | OnTime | 14d (336 h) |
| 14 days plus time-of-day offset | 13d9h30m, 14d9h30m | 14d9h30m | OnTime | 14d9h30m (345.5 h) |
| one tick under 15 days | 13d, 15d − Tick | 15d − Tick | OnTime | 15d − Tick |
| exactly 15 days | 13d, 15d | 15d | Late | 15d (360 h) |
| one skipped day | 13d20h, 15d20h | 15d20h | Late | 15d20h |
| exactly 16 days | 13d, 16d | 16d | Late | 16d (384 h) |
| a hair past 16 | 13d, 16d + Tick | 16d + Tick | Missing | none |
| two skipped days | 13d20h, 16d20h | 16d20h | Missing | none |
| no reading, mid-window | 13d | 15d | null | none |
| no reading, one tick before deadline | 13d | 16d − Tick | null | none |
| no reading, at deadline | 13d | 16d | Missing | none |
| no reading at all, past deadline | (empty) | 16d + Tick | Missing | none |
| readings stop at day 10 (vanished), before deadline | 8d, 9d, 10d | 12d | null | none |
| readings stop at day 10 (vanished), past deadline | 8d, 9d, 10d | 17d | Missing | none |
| found after deadline | 17d | 17d | Missing | none |
| earliest qualifying reading wins | 14d2h, 15d2h | 15d2h | OnTime | 14d2h |
| only pre-day readings | 13d23h59m | 13d23h59m | null | none |

- **`DayReading_Resolve_Day7Table_SameRuleShifted`** (day 7, tolerance 2; Q11's proposed default):

| Case | Reading ages | now age | Expected | Chosen age |
| --- | --- | --- | --- | --- |
| on time with offset | 6d3h, 7d3h | 7d3h | OnTime | 7d3h |
| exactly 8 days | 6d, 8d | 8d | Late | 8d |
| one skipped day | 6d3h, 8d3h | 8d3h | Late | 8d3h |
| exactly 9 days | 6d, 9d | 9d | Late | 9d |
| a hair past 9 | 6d, 9d + Tick | 9d + Tick | Missing | none |
| no reading, one tick before deadline | 6d | 9d − Tick | null | none |
| no reading, at deadline | 6d | 9d | Missing | none |
| nothing yet | (empty) | 7d | null | none |

- **`DayReading_Resolve_DaylightSavingFallBack_LateWithNoSkippedDay`**: this pins the plan's claim that a clock change alone can make a reading late. US daylight saving ends on Sunday 2026-11-01 at 02:00 Pacific. The collector reads at 10:00 Pacific every day, which is 17:00Z during PDT and 18:00Z during PST, so the one gap across the change is 25 hours.
  - Publish at `2026-10-17T17:30:00Z`.
  - Readings: `2026-10-30T17:00Z`, `2026-10-31T17:00Z` (10:00 PDT, age 13d23h30m, does not qualify) and `2026-11-01T18:00Z` (10:00 PST, age 15d0h30m).
  - Day 14, `now = 2026-11-01T18:00Z`. Expect `Late`, the 11-01 reading, and `AgeHours == 360.5`.
  - Second assertion: the same instants written with Pacific offsets (`-07:00` before the change, `-08:00` after) give an equal result. This proves offsets don't move ages.
- **`DayReading_Resolve_PublishTimeRecomputed_UsesThePublishTimePassed`**: this pins the `SettleBy` recompute from plan point 7. The uploads-page time is `Pu = P − 1 day`; the stats time is `Ps = P`.
  - One reading at `P + 15d12h`. Against `Pu`, its age is 16d12h, giving `Missing`. Against `Ps`, its age is 15d12h, giving `Late` with `AgeHours == 372`.
  - No readings, `now = P + 15d12h`. `Pu` gives `Missing`; `Ps` gives null.
  - `Deadline(Ps, 14, 2) == P + 16d` and `Deadline(Pu, 14, 2) == P + 15d`.
- **`DayReading_Resolve_UnorderedReadings_PicksEarliestQualifying`**:
  - readings at ages 15d, 14d3h, 13d and 16d, in that order, give `OnTime` with the 14d3h reading;
  - the same set sorted gives an equal result;
  - the same set reversed also gives an equal result.
- **`DayReading_Resolve_SameReadingsBothDays_EachDayPicksItsOwnReading`**:
  - daily readings at ages 6d2h through 14d2h;
  - day 7 gives `OnTime` with the 7d2h reading;
  - day 14 gives `OnTime` with the 14d2h reading.
- **`DayReading_Deadline_IsPublishPlusDayPlusTolerance`**:
  - `Deadline(P, 14, 2) == P + 16d` and `Deadline(P, 7, 2) == P + 9d`;
  - with tolerance 1, `Deadline(P, 7, 1) == P + 8d`. This shows that a different Q11 answer is only a parameter change.

### 2. `tests/PBA.Application.Tests/FormatPredictor/ViewLevelsTests.cs`

Levels are `[1_000, 10_000, 100_000]`.

- **`Reached_ViewsAroundEachLevel_FlagsAtOrAbove`**, a theory of (views → flags):

| Views | Flags |
| --- | --- |
| 0 | F, F, F |
| 999 | F, F, F |
| 1,000 | T, F, F |
| 9,999 | T, F, F |
| 10,000 | T, T, F |
| 99,999 | T, T, F |
| 100,000 | T, T, T |
| 5,000,000 | T, T, T |

- **`Reached_FlagsFollowLevelOrder_OnePerLevel`**: with levels `[500, 2_000, 50_000]` and views 2,000, the result has `Count == 3` and is `[T, T, F]`. This proves the configured levels are used, not constants.

### 3. `tests/PBA.Application.Tests/FormatPredictor/ViewCountEpochTests.cs`

Epochs are `[2025-03-31, 2026-08-27, 2026-11-16]` unless stated.

- **`Classify_Table_EpochAtPublishAndBoundaryDayTouch`**, rows of (case, publish, day, expected epoch start, expected crossed):

| Case | Publish (UTC) | Day | Epoch started on | Crossed |
| --- | --- | --- | --- | --- |
| before first boundary, clear | 2025-01-10T12:00 | 14 | null | false |
| window spans a boundary | 2025-03-20T12:00 | 14 | null | true |
| window ends exactly at D 00:00 | 2025-03-17T00:00 | 14 | null | true |
| window ends one tick before D | 2025-03-17T00:00 − 1 tick | 14 | null | false |
| published at D 00:00 | 2025-03-31T00:00 | 14 | 2025-03-31 | true |
| published late on D | 2025-03-31T23:59:59 | 14 | 2025-03-31 | true |
| published the day after D | 2025-04-01T00:00 | 14 | 2025-03-31 | false |
| between boundaries, clear | 2026-11-01T00:00 | 7 | 2026-08-27 | false |
| day 7 clear, day 14 crosses (day 7) | 2026-11-05T12:00 | 7 | 2026-08-27 | false |
| day 7 clear, day 14 crosses (day 14) | 2026-11-05T12:00 | 14 | 2026-08-27 | true |
| after last boundary | 2027-01-04T15:00 | 14 | 2026-11-16 | false |

- **`Classify_NonUtcOffset_UsesUtcDate`**: publish `2025-03-30T17:00-08:00`, which is `2025-03-31T01:00Z`, gives epoch start `2025-03-31` and crossed true. Using the local date would wrongly give null.
- **`Classify_NoEpochs_IndexZeroNeverCrossed`**: an empty list gives `(null, false)` for any publish time.

### 4. `tests/PBA.Application.Tests/FormatPredictor/LikelyShortRuleTests.cs`

- **`IsLikelyShort_Table_DurationAgainstCutoff`**, with max 180:

| Duration | Result |
| --- | --- |
| null | null |
| 0 | null (live or upcoming; gap 9) |
| 1 | true |
| 180 | true |
| 181 | false |
| 3,600 | false |

- **`IsLikelyShort_UsesConfiguredCutoff`**: with max 60, a duration of 60 gives true and 61 gives false.

---

## Implementation

Namespace for every file: `PBA.Application.Features.FormatPredictor.Tracking`. Folder: `src/PBA.Application/Features/FormatPredictor/Tracking/`. Section 12 creates the folder with `TrackingThresholds.cs`; create the folder if this section lands first. Use one type per file, add XML doc summaries on public types, and keep every method under 50 lines.

### 1. `ViewReading.cs`

```csharp
/// <summary>One stored or about-to-be-saved view reading: the snapshot's capture instant and views.</summary>
public sealed record ViewReading(DateTimeOffset CapturedAt, long Views);
```

### 2. `ReadingResult.cs`

```csharp
/// <summary>A resolved day result. Reading and AgeHours are set for OnTime and Late, and both are null
/// for Missing. "Not yet" is never a ReadingResult: DayReading.Resolve returns null instead.</summary>
public sealed record ReadingResult(ReadingStatus Status, ViewReading? Reading, double? AgeHours);
```

Use private static helpers in `DayReading` (or static factories on the record) so that a `Missing` result can't be built with a reading, and an `OnTime` or `Late` result can't be built without one.

### 3. `DayReading.cs`

```csharp
public static class DayReading
{
    /// The instant after which day `day` can no longer be read: publishedAt + (day + lateToleranceDays) days.
    public static DateTimeOffset Deadline(DateTimeOffset publishedAt, int day, int lateToleranceDays);

    /// Null = not yet. Readings may be in any order. Owner decision Q9, shifted for day 7 (Q11).
    public static ReadingResult? Resolve(DateTimeOffset publishedAt, IReadOnlyList<ViewReading> readings,
                                         int day, int lateToleranceDays, DateTimeOffset now);
}
```

`Resolve` behaviour (gap 2):
1. `start = TimeSpan.FromDays(day)`, `lateFrom = TimeSpan.FromDays(day + 1)`, `lateUntil = TimeSpan.FromDays(day + lateToleranceDays)`.
2. `first` = the reading with the minimum `CapturedAt` among readings where `CapturedAt - publishedAt >= start`.
3. If `first` exists, with `age = first.CapturedAt - publishedAt`:
   - `age < lateFrom` gives `OnTime(first, age.TotalHours)`;
   - `age <= lateUntil` gives `Late(first, age.TotalHours)`;
   - otherwise `Missing`.
4. If `first` does not exist: `now >= Deadline(publishedAt, day, lateToleranceDays)` gives `Missing`; otherwise return `null`.

The method never reads a clock, never filters on status and never knows about vanishing. Callers pass `thresholds.ReadingDay` or `thresholds.EarlyReadingDay`, and `thresholds.LateToleranceDays`.

### 4. `ViewLevels.cs`

```csharp
public static class ViewLevels
{
    /// One flag per level, in the levels' order: views >= level.
    public static IReadOnlyList<bool> Reached(long views, IReadOnlyList<long> levels);
}
```

Return a new array exposed as `IReadOnlyList<bool>`. Callers pass `thresholds.Levels`.

### 5. `EpochClassification.cs`

```csharp
/// <summary>EpochStartedOn: the latest boundary at or before publish (null = before the first). CrossedEpochChange:
/// the window [publish, publish + day days] touches a boundary DAY (YouTube gives dates, not times).</summary>
public sealed record EpochClassification(DateOnly? EpochStartedOn, bool CrossedEpochChange);
```

### 6. `ViewCountEpoch.cs`

```csharp
public static class ViewCountEpoch
{
    public static EpochClassification Classify(DateTimeOffset publishedAt, int day, IReadOnlyList<DateOnly> epochs);
}
```

- Each boundary instant is `new DateTimeOffset(epoch.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)`.
- `EpochStartedOn` is the last epoch whose boundary instant is `<= publishedAt` (the list is sorted), or null.
- `startDate = DateOnly.FromDateTime(publishedAt.UtcDateTime)` and `endDate = DateOnly.FromDateTime(publishedAt.AddDays(day).UtcDateTime)`. `CrossedEpochChange` is true if any epoch satisfies `startDate <= epoch && epoch <= endDate`.
- Callers pass `thresholds.ViewCountEpochs` and the row's day, so the day-7 and day-14 rows each get their own crossing flag.

### 7. `LikelyShortRule.cs`

```csharp
public static class LikelyShortRule
{
    /// Null when the duration is unknown or zero (live/upcoming); otherwise duration <= maxSeconds.
    /// A guess: the API gives no aspect ratio (plan point 12).
    public static bool? IsLikelyShort(int? durationSeconds, int maxSeconds);
}
```

Callers pass `thresholds.LikelyShortMaxSeconds`. If section 13's `VideoStats.DurationSeconds` is a `long`, section 16 narrows it with `checked((int)...)`, since a duration can't exceed `int`.

---

## Files

New, Application (`src/PBA.Application/Features/FormatPredictor/Tracking/`):
- `ViewReading.cs`
- `ReadingResult.cs`
- `DayReading.cs`
- `ViewLevels.cs`
- `EpochClassification.cs`
- `ViewCountEpoch.cs`
- `LikelyShortRule.cs`

New, tests (`tests/PBA.Application.Tests/FormatPredictor/`):
- `DayReadingTests.cs`
- `ViewLevelsTests.cs`
- `ViewCountEpochTests.cs`
- `LikelyShortRuleTests.cs`

Not touched here:
- `TrackingThresholds.cs` (section 12);
- `ReadingStatus` and its pinning in `StoredEnumValuesTests` (section 11);
- every Infrastructure file. `VideoSettler`, `TrackingStep` and the `SettleBy` computation all belong to section 16.

---

## Done when

- `dotnet build` passes with no warnings. Warnings are errors.
- `dotnet test tests/PBA.Application.Tests --filter "FullyQualifiedName~FormatPredictor"` passes, including every table row above.
- Changing any boundary makes at least one row fail:
  - `<` to `<=` at N+1 days, `<=` to `<` at N+T days, or `>=` to `>` at the deadline;
  - truncating ages to whole days;
  - picking the first reading by list position instead of by `CapturedAt`;
  - `>` instead of `>=` for level flags;
  - local dates instead of UTC dates for epochs;
  - treating a zero duration as a Short.
- No type in `PBA.Application` references `PBA.Infrastructure`. The existing architecture tests stay green.
- No file exceeds 400 lines, no method exceeds 50, and no rule reads a clock.
