# Section 12: Tracking options

## What this section delivers

This section adds the slice 3 settings and nothing that acts on them. After it is built:

1. **`FormatPredictorTrackingOptions`**, a new `Tracking` block under the existing `FormatPredictor` options, holding the eleven settings from plan section 3.1.
2. **`FormatPredictorQuotaOptions.BatchGetStatsPerMinute`** (default 600), the per-minute ceiling that section 13's `PerMinutePacer` reads.
3. **Validator rules** for both, in the existing `FormatPredictorOptionsValidator`. A bad value stops startup through the existing `ValidateOnStart` binding.
4. **The defaults-only `Tracking` block** in `src/PBA.Api/appsettings.json`, plus the new `Quota` key.
5. **`TrackingThresholds`**, the plain Application mirror of the options, in `src/PBA.Application/Features/FormatPredictor/Tracking/`, and the single mapping from options to it.
6. **The architecture test edit**: `FormatPredictorArchitectureTests.SharedSeamTypes` gains `FormatPredictorTrackingOptions`.

**Depends on:** section 03 (options, validator, `AddFormatPredictorOptions`, `OptionsValidationTests`); section 05 (`FormatPredictorArchitectureTests`); section 06 (`RetentionPolicy`, `RetentionLimits`). It needs no slice 3 entity and can be built in parallel with section 11.

**Blocks:** section 13 (`PerMinutePacer` reads `Quota.BatchGetStatsPerMinute`); section 14 (rules take `TrackingThresholds` values); section 16 (`TrackingStep`, `VideoSettler`, `ChannelVanishRule`, `TrackingPlanner` get thresholds through `ToThresholds()`); section 17 (`ExistenceSweepStep` uses `ExistenceRecheckDays`).

This section writes **no** rule logic, steps or entities.

---

## Background you need

Slice 3 adds daily tracking of each enrolled channel's new videos: day-7 and day-14 readings, settled results, and a 25-day existence re-check that keeps stored rows from passing YouTube's 30-day clock unrefreshed. Slices 1 to 3 run only on synthetic `FIXTURE_` data, and both feature flags stay off by default.

**Layering.** `PBA.Application` references only `PBA.Domain`. Options classes live in `PBA.Infrastructure.Configuration`, so Application code gets a plain record mirror. Two mirrors already exist:
- `RetentionLimits` (`PBA.Application.Features.FormatPredictor.Retention`), built by `RetentionSweeper.ToLimits(FormatPredictorRetentionOptions r)`, a private static method in `src/PBA.Infrastructure/Services/FormatPredictor/RetentionSweeper.cs`.
- `EnrolmentThresholds` (`PBA.Application.Features.FormatPredictor.Enrolment`), built inside `EnrolmentEvaluator`'s private `RunState` class.

**Validation is the safety net.** The XML doc on `FormatPredictorOptionsValidator` says it "stops the app on a Format Predictor setting that could keep YouTube data past policy, mass-delete history, overspend quota, or put fixture rows in the prod database". Every new rule here is there for one of those reasons, or because a value would make a later rule meaningless.

### Types from earlier sections (names are fixed; do not redefine)

`src/PBA.Infrastructure/Configuration/FormatPredictorOptions.cs`, namespace `PBA.Infrastructure.Configuration`:
- `public sealed class FormatPredictorOptions`, with `const string SectionName = "FormatPredictor"`.
- Init-only properties: `Enabled`, `DerivedMetricsApproved`, `ApprovalReference`, `ConfirmApprovalRevoked`, `Source`, `Quota`, `Retention`, `Enrolment`, `Discovery`, each nested block initialised with `= new()`.

`FormatPredictorQuotaOptions`: `const string QuotaTimeZoneId = "America/Los_Angeles"`; ceilings `SharedDailyUnits` (4000), `SearchDailyCalls` (90), `BatchGetStatsDailyCalls` (5000); configurable Google limits `SharedGoogleLimit` (10000), `SearchGoogleLimit` (100), `BatchGetStatsGoogleLimit` (10000).

`FormatPredictorRetentionOptions`: `SafetyMarginDays` (1), `UnapprovedDays` (30), `MetadataDays` (30), `TextDays` (30), `ConfirmationDays` (30), `ApprovedMonths` (36), `OwnTableDays` (400). Doc: "Every limit is applied minus SafetyMarginDays, so a 30-day rule deletes at 29."

`FormatPredictorOptionsValidator(IHostEnvironment environment, Func<string, TimeZoneInfo> resolveTimeZone) : IValidateOptions<FormatPredictorOptions>`:
- `Validate` builds a `List<string> failures` and calls private `ValidateRetention`, `ValidateQuota`, `ValidateGates` and `ValidateQuotaZone`.
- Private consts `PolicyDays = 30`, `PolicyMonths = 36`, `ShortestMonthDays = 28`, `Prefix = FormatPredictorOptions.SectionName`.
- Every message starts with `"{Prefix}:<Block>:<Setting>"`.

`AddFormatPredictorOptions(IServiceCollection, IConfiguration)` in `src/PBA.Infrastructure/DependencyInjection.FormatPredictor.cs` binds with `ValidateOnStart()` and registers the validator. It needs no change: the new block is a property of the bound class.

**The real safety margin.** `RetentionPolicy` (`src/PBA.Application/Features/FormatPredictor/Retention/RetentionPolicy.cs`) applies it in one place: `DaysBack(int limitDays, RetentionLimits limits, DateTimeOffset now) => now.AddDays(-(limitDays - limits.SafetyMarginDays))`, used by `ConfirmationCutoff` and the `Metadata` and `Text` cutoffs. With the defaults an unconfirmed or unrefreshed row goes after **29** days. The margin is the configurable `Retention.SafetyMarginDays`.

Test helpers in `tests/PBA.Infrastructure.Tests/FormatPredictor/`: `TestHostEnvironment(string environmentName)`; `OptionsValidationTests` private helpers `Validate(options, environment = "Development", resolver = null)`, `WithRetention(...)`, `FlattenFormatPredictorSection(path)` and `Flatten(JsonElement, prefix, values)` (they read `appsettings.json` with `System.Text.Json` because the test project has no JSON configuration provider), `FindAppsettingsPath()`.

**The architecture test.** `FormatPredictorArchitectureTests.Architecture_FormatPredictorNeverReferencesOAuthClientOrGoogleSdk` scans every type in `PBA.Infrastructure.Services.FormatPredictor`, `PBA.Application.Features.FormatPredictor` and `PBA.Domain.Entities.FormatPredictor`, plus the explicit `SharedSeamTypes` array (seam types, all options classes, the validator). It asserts no member signature references `IYouTubeApiClient` or a `Google.Apis*` assembly. `PBA.Infrastructure.Configuration` is not a scanned namespace, so each options class is listed by hand. `TrackingThresholds` is already in a scanned namespace and must **not** be added.

---

## Plan gaps resolved in this section

1. **List defaults and the configuration binder.**
   - `Microsoft.Extensions.Configuration.Binder` **adds** configured items to a collection property that already holds items rather than replacing them (High confidence, from the binder's collection handling).
   - If `Levels` defaulted to three values in the class and `appsettings.json` also listed three, binding would produce six.
   - **Resolution:** `ViewCountEpochs` and `Levels` are **nullable and not initialised**; null means "use the default". Defaults live in public static properties `DefaultViewCountEpochs` and `DefaultLevels`. Methods `ViewCountEpochsOrDefault()` and `LevelsOrDefault()` resolve the effective list (methods, so neither the binder nor `Assert.Equivalent` sees them). Adding one config key (`...:ViewCountEpochs:3`) gives exactly one more epoch, which is the plan's promise ("a new change needs one config line and no code"). `new FormatPredictorOptions()` stays valid.
   - Tests 2.2 and 2.3 prove this on the shipped JSON.
2. **One mapping, not one per consumer.** Tracking thresholds have at least five consumers in sections 16 and 17. **Resolution:** one public instance method, `FormatPredictorTrackingOptions.ToThresholds()`, beside the fields it maps. A reflection test pins every field by name. The retention and enrolment mappings are left as they are.
3. **The existence re-check bound covers every clock the sweep refreshes.** Plan point 10 has the sweep refresh metadata, flags and text rows on the same 25-day trigger, and those expire on `MetadataDays` and `TextDays` minus the margin. **Resolution:** `ExistenceRecheckDays < min(ConfirmationDays, MetadataDays, TextDays) - SafetyMarginDays`, strictly below, read from the configured retention block. The message names whichever clock binds, for example `FormatPredictor:Tracking:ExistenceRecheckDays (25) must be below Retention:MetadataDays (20) minus SafetyMarginDays (1)`.
4. **Floors the plan leaves open:**
   - `ObservationDays`, `EarlyReadingDay`, `ReadingDay`, `LikelyShortMaxSeconds` and `ExistenceRecheckDays` must each be `>= 1`. `UploadsGraceDays >= 0`.
   - `LateToleranceDays >= 1`: a once-a-day collector needs at least one day after the reading day to land a reading at all.
   - `EarlyReadingDay + LateToleranceDays < ReadingDay` (planned): the day-7 window must close before day 14 begins.
   - `VanishAfterMisses >= 2`. A vanish deletes raw data at the next retention run and cannot be undone. Plan point 8 makes the two-miss rule the guard against a false omission from a `videos.list` whose atomicity is Unverified, so a value of 1 is a "mass-delete history" setting.
   - `MinHoursBetweenMisses >= 12`. Plan point 8 names the hazard of two misses an hour apart across Pacific midnight. No upper bound: a large value only delays a vanish.
5. **Per-minute Google limit.** `BatchGetStatsPerMinute` must be between 1 and 600. The 600 is a validator constant, `GoogleBatchGetStatsPerMinute = 600`, not a new config key.
6. **Epochs stay dates in the mirror.** Options and `TrackingThresholds` both hold `DateOnly`, because YouTube announces dates. Section 14's `ViewCountEpoch.Classify` takes `IReadOnlyList<DateOnly>` and turns each date into 00:00 UTC itself (plan point 13), so the conversion lives in one place. An empty list is valid. "Sorted, distinct" is checked as strictly ascending.
7. **Levels are `long`**, because they are compared with view counts, which are `long`. Exactly three, each `> 0`, strictly ascending.
8. **Tracking is validated whether or not `Enabled` is true**, like retention.
9. **The mirror copies lists into arrays**, so Application code can't see a later change to a bound `List<T>`. Record equality on `TrackingThresholds` compares lists by reference, so tests compare with `Assert.Equivalent`, never `==`.

---

## Tests first

Conventions: xUnit 2.9.3, `Method_Scenario_ExpectedResult`, Arrange-Act-Assert. Each failing case changes **one** value from valid defaults and asserts the `FormatPredictor:...` setting name appears in `FailureMessage`. Each rule has a passing boundary case beside its failing one.

### 1. `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingOptionsValidationTests.cs` (new)

Local helpers: `Validate(FormatPredictorOptions options)` calls `new FormatPredictorOptionsValidator(new TestHostEnvironment("Development"), TimeZoneInfo.FindSystemTimeZoneById).Validate(Options.DefaultName, options)`; `WithTracking(FormatPredictorTrackingOptions tracking)` returns `new FormatPredictorOptions { Tracking = tracking }`.

- `TrackingDefaults_MatchPlanTable`: a fresh `FormatPredictorTrackingOptions` has `ObservationDays` 60, `UploadsGraceDays` 2, `EarlyReadingDay` 7, `ReadingDay` 14, `LateToleranceDays` 2, `LikelyShortMaxSeconds` 180, `VanishAfterMisses` 2, `MinHoursBetweenMisses` 20, `ExistenceRecheckDays` 25; `ViewCountEpochs` and `Levels` null; `ViewCountEpochsOrDefault()` equals `[2025-03-31, 2026-08-27, 2026-11-16]`; `LevelsOrDefault()` equals `[1000, 10000, 100000]`; and `new FormatPredictorQuotaOptions().BatchGetStatsPerMinute == 600`.
- `Validate_DefaultsWithTracking_Succeed`.
- `Validate_DayCountBelowOne_Fails`: a `[Theory]` over `ObservationDays`, `EarlyReadingDay`, `ReadingDay`, `LateToleranceDays`, `LikelyShortMaxSeconds` and `ExistenceRecheckDays`; each set to 0 through a `switch` (the `Validate_LimitPlusMarginOver30_Fails` pattern); `Failed` with `FormatPredictor:Tracking:<name>` in the message.
- `Validate_UploadsGraceDays_ZeroAllowedNegativeFails`: 0 succeeds, -1 fails.
- `Validate_EarlyWindowReachesReadingDay_Fails`: `EarlyReadingDay 7, LateToleranceDays 7, ReadingDay 14` fails naming `FormatPredictor:Tracking:ReadingDay`; `LateToleranceDays 6` succeeds; `EarlyReadingDay 14, ReadingDay 14` fails.
- `Validate_VanishAfterMissesBelowTwo_Fails`: 1 fails, 2 succeeds.
- `Validate_MinHoursBetweenMissesBelowTwelve_Fails`: 11 fails, 12 succeeds, 200 succeeds.
- `Validate_ExistenceRecheckNotBelowConfirmationMinusMargin_Fails`: with default retention, 29 fails and 28 succeeds; with `Retention.SafetyMarginDays = 3`, 27 fails and 26 succeeds.
- `Validate_ExistenceRecheckNotBelowMetadataOrTextClock_Fails`: a theory over `MetadataDays` and `TextDays`; that clock set to 20 with recheck 25 fails, naming both `FormatPredictor:Tracking:ExistenceRecheckDays` and the clock; recheck 18 succeeds.
- `Validate_EpochsNotStrictlyAscending_Fails`: `[2026-08-27, 2025-03-31]` fails; `[2025-03-31, 2025-03-31]` fails; the three defaults plus `2027-05-01` succeed; `[]` succeeds. Failures name `FormatPredictor:Tracking:ViewCountEpochs`.
- `Validate_LevelsShape_Fails`: a theory with `long[]` cases, each failing with `FormatPredictor:Tracking:Levels`: `[1000, 10000]`; `[1000, 10000, 100000, 1000000]`; `[10000, 1000, 100000]`; `[1000, 1000, 100000]`; `[0, 10, 100]`. A separate `Validate_LevelsAscendingThree_Succeeds` checks `[500, 5000, 50000]`.
- `Validate_BatchGetStatsPerMinuteOutOfRange_Fails`: 0 and 601 fail naming `FormatPredictor:Quota:BatchGetStatsPerMinute`; 1 and 600 succeed.
- `Validate_SeveralTrackingErrors_AllReported`: `ReadingDay = 0` and `VanishAfterMisses = 1` together give a message containing both names.

### 2. `tests/PBA.Infrastructure.Tests/FormatPredictor/OptionsValidationTests.cs` (modify)

**2.0 Helper fix (first).** `Flatten` recurses only into objects today, so a JSON array becomes one raw `"[...]"` value. Add a `JsonValueKind.Array` branch that enumerates with index `i` and recurses with prefix `$"{prefix}:{i}"`.

**2.1 `Defaults_BothGatesOff` (extend):** the existing `Assert.Equivalent(defaults.Quota, bound.Quota, strict: true)` now also covers `BatchGetStatsPerMinute`. Add `Assert.Equivalent(defaults.Tracking.ToThresholds(), bound.Tracking.ToThresholds(), strict: true)`: compare the mapped thresholds, because class defaults hold null lists while the JSON holds values.

**2.2 `Bind_ShippedTrackingBlock_ListsHoldExactlyShippedValues` (new):** bind the flattened shipped section; `bound.Tracking.Levels` equals `[1000, 10000, 100000]`; `bound.Tracking.ViewCountEpochs` equals the three dates in order, count exactly 3. This fails if list defaults are ever initialised in the class.

**2.3 `Bind_OneExtraEpochKey_AddsExactlyOneEpoch` (new):** add `["FormatPredictor:Tracking:ViewCountEpochs:3"] = "2027-05-01"` (the environment form `FormatPredictor__Tracking__ViewCountEpochs__3`); after binding there are 4 epochs, the last `2027-05-01`, and `Validate(bound).Succeeded`.

**2.4 `Startup_ShippedAppsettings_PassValidation` (new):** build `IConfiguration` from the flattened shipped section, register with `TestHostEnvironment("Development")` and `AddFormatPredictorOptions`; `provider.GetRequiredService<IStartupValidator>().Validate()` does not throw (`Record.Exception` is null).

**2.5 `Startup_InvalidTrackingOptions_HostFailsToStart` (new):** follow `Startup_InvalidOptions_HostFailsToStart` with `["FormatPredictor:Tracking:ExistenceRecheckDays"] = "29"`; the `OptionsValidationException` message contains `FormatPredictor:Tracking:ExistenceRecheckDays`.

### 3. `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingThresholdsMappingTests.cs` (new)

- `ToThresholds_EveryScalarCopiedByName`: options with distinct non-default values (`ObservationDays 61`, `UploadsGraceDays 1`, `EarlyReadingDay 6`, `ReadingDay 15`, `LateToleranceDays 4`, `LikelyShortMaxSeconds 179`, `VanishAfterMisses 3`, `MinHoursBetweenMisses 21`, `ExistenceRecheckDays 24`); by reflection, every `int` property of `TrackingThresholds` equals the same-named options property. Distinct values make a transposed `EarlyReadingDay`/`ReadingDay` fail.
- `ToThresholds_PropertyNamesMatchOptions`: the public instance property name sets of `TrackingThresholds` and `FormatPredictorTrackingOptions` are equal.
- `ToThresholds_EpochsCopiedAsDates`: options with `ViewCountEpochs = [2026-08-27]` map to exactly `[new DateOnly(2026, 8, 27)]`.
- `ToThresholds_NullLists_UseDefaults`: a fresh options instance maps to the three default dates and the three default levels.
- `ToThresholds_ListsAreCopies`: options built with a `List<long>` for `Levels`, mapped, then changed (`list[0] = 7`); the mapped `Levels[0]` is still the original value.

### 4. `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorArchitectureTests.cs` (modify)

Add `typeof(FormatPredictorTrackingOptions)` to `SharedSeamTypes`, after `typeof(FormatPredictorDiscoveryOptions)`. Nothing else changes. `VideoStats` and `VideoDetails` are added by section 13.

---

## Implementation

### 1. `FormatPredictorTrackingOptions`: `src/PBA.Infrastructure/Configuration/FormatPredictorTrackingOptions.cs`

Namespace `PBA.Infrastructure.Configuration`. A `sealed class` with init-only properties, each with an XML doc from the plan table's "Rule" column.

| Property | Type | Default | Doc gist |
| --- | --- | --- | --- |
| `ObservationDays` | `int` | 60 | Videos published from `EnrolledAt` up to this many days later are tracked |
| `UploadsGraceDays` | `int` | 2 | Uploads are checked until `ObservationDays` plus this |
| `EarlyReadingDay` | `int` | 7 | The day-7 row |
| `ReadingDay` | `int` | 14 | The day-14 result |
| `LateToleranceDays` | `int` | 2 | Readings up to the reading day plus this still count; late after the first day |
| `LikelyShortMaxSeconds` | `int` | 180 | Duration at or under this means likely Short (a guess, plan point 12) |
| `VanishAfterMisses` | `int` | 2 | Counted misses before a video or enrolled channel is `Vanished` |
| `MinHoursBetweenMisses` | `int` | 20 | A miss counts only on a later quota day **and** at least this long after the last counted miss |
| `ExistenceRecheckDays` | `int` | 25 | Sweep refreshes rows older than this; must stay below every refreshed clock minus the margin |
| `ViewCountEpochs` | `IReadOnlyList<DateOnly>?` | not initialised (null) | Dates YouTube changed view counting; each means 00:00 UTC on that date |
| `Levels` | `IReadOnlyList<long>?` | not initialised (null) | View thresholds, exactly three, ascending |

```csharp
public static IReadOnlyList<DateOnly> DefaultViewCountEpochs { get; }   // 2025-03-31, 2026-08-27, 2026-11-16
public static IReadOnlyList<long> DefaultLevels { get; }                // 1_000, 10_000, 100_000
public IReadOnlyList<DateOnly> ViewCountEpochsOrDefault();
public IReadOnlyList<long> LevelsOrDefault();
public TrackingThresholds ToThresholds();
```

Doc comment on `ViewCountEpochs` and `Levels`: not initialised because the configuration binder adds configured items to an existing list; null means the static default. Class summary: `ToThresholds()` is the one mapping to the Application mirror.

`ToThresholds()` copies the nine `int`s by name, `ViewCountEpochsOrDefault().ToArray()` and `LevelsOrDefault().ToArray()`, using named arguments so a transposition is visible in review.

### 2. `FormatPredictorOptions`: add the block

After `Discovery`: `public FormatPredictorTrackingOptions Tracking { get; init; } = new();`

### 3. `FormatPredictorQuotaOptions`: add the per-minute ceiling

After `BatchGetStatsDailyCalls`: `public int BatchGetStatsPerMinute { get; init; } = 600;`. Doc: Google allows 600 `videos.batchGetStats` calls a minute; section 13's pacer waits before the quota guard so a burst never trips the limit.

### 4. `FormatPredictorOptionsValidator`: new rules

1. Add `private const int GoogleBatchGetStatsPerMinute = 600;` beside `PolicyDays`.
2. In `ValidateQuota`: `q.BatchGetStatsPerMinute` between 1 and `GoogleBatchGetStatsPerMinute`; message `$"{Prefix}:Quota:BatchGetStatsPerMinute must be between 1 and {GoogleBatchGetStatsPerMinute} (Google's per-minute limit); was {value}."`.
3. In `Validate`, call `ValidateTracking(options.Tracking, options.Retention, failures);` after `ValidateQuota`.
4. `ValidateTracking` delegates to small private static methods, each under 50 lines, appending to `failures` without returning early:
   - `ValidateTrackingRanges(t, failures)`: the `>= 1` floors, `UploadsGraceDays >= 0`, `VanishAfterMisses >= 2`, `MinHoursBetweenMisses >= 12`, in the tuple-array-and-`Where` style of `ValidateRetention`; message `$"{Prefix}:Tracking:{name} must be >= {floor}; was {value}."`.
   - `ValidateReadingDays(t, failures)`: `t.EarlyReadingDay + t.LateToleranceDays < t.ReadingDay`; the message names `ReadingDay`, `EarlyReadingDay` and `LateToleranceDays` with their values.
   - `ValidateRecheck(t, r, failures)`: for each of `ConfirmationDays`, `MetadataDays`, `TextDays`, fail when `t.ExistenceRecheckDays >= days - r.SafetyMarginDays`; message `$"{Prefix}:Tracking:ExistenceRecheckDays ({t.ExistenceRecheckDays}) must be below Retention:{clock} ({days}) minus SafetyMarginDays ({r.SafetyMarginDays}): rows would expire before the sweep refreshes them."`; a one-line comment points at `RetentionPolicy.DaysBack`.
   - `ValidateEpochs(t, failures)`: on `t.ViewCountEpochsOrDefault()`, every adjacent pair strictly increasing; message `"{Prefix}:Tracking:ViewCountEpochs must be sorted ascending with no duplicates."`.
   - `ValidateLevels(t, failures)`: on `t.LevelsOrDefault()`, count exactly 3, every level `> 0`, strictly ascending; one message per broken condition, each starting `{Prefix}:Tracking:Levels`.

### 5. `appsettings.json`: defaults only

In `src/PBA.Api/appsettings.json` inside `"FormatPredictor"` (edit **only this file**, never any `appsettings.*.json`):
- in `"Quota"`, after `"BatchGetStatsDailyCalls": 5000`, add `"BatchGetStatsPerMinute": 600`;
- after the `"Discovery"` block:

```json
"Tracking": {
  "ObservationDays": 60,
  "UploadsGraceDays": 2,
  "EarlyReadingDay": 7,
  "ReadingDay": 14,
  "LateToleranceDays": 2,
  "LikelyShortMaxSeconds": 180,
  "VanishAfterMisses": 2,
  "MinHoursBetweenMisses": 20,
  "ExistenceRecheckDays": 25,
  "ViewCountEpochs": [ "2025-03-31", "2026-08-27", "2026-11-16" ],
  "Levels": [ 1000, 10000, 100000 ]
}
```

ISO dates bind through `DateOnly`'s type converter with the invariant culture (Moderate-high confidence; tests 2.2 and 2.4 prove it on the shipped file).

### 6. `TrackingThresholds`: `src/PBA.Application/Features/FormatPredictor/Tracking/TrackingThresholds.cs`

```csharp
/// <summary>The tracking settings as plain values the Application rules use. Mapped from
/// FormatPredictorTrackingOptions.ToThresholds() (Infrastructure), because Application cannot reference
/// Infrastructure (same pattern as RetentionLimits and EnrolmentThresholds). Startup validation has already
/// guaranteed the ranges. ViewCountEpochs are dates meaning 00:00 UTC; lists are copies.</summary>
public sealed record TrackingThresholds(
    int ObservationDays, int UploadsGraceDays, int EarlyReadingDay, int ReadingDay, int LateToleranceDays,
    int LikelyShortMaxSeconds, int VanishAfterMisses, int MinHoursBetweenMisses, int ExistenceRecheckDays,
    IReadOnlyList<DateOnly> ViewCountEpochs, IReadOnlyList<long> Levels);
```

Property names must equal the options' names (test 3.2). No behaviour. Section 14 relies on this exact shape.

### 7. How consumers get thresholds (for sections 13 to 17; nothing to build here)

- Infrastructure services read `options.CurrentValue.Tracking.ToThresholds()` **once per run**, the way `EnrolmentEvaluator` reads options once into `RunState`, and pass the record to the pure rules (section 14).
- `PerMinutePacer` (section 13) reads `options.CurrentValue.Quota.BatchGetStatsPerMinute` directly.
- `FormatPredictorSettingsReader` and the status DTO are not touched here; section 17 owns status additions.

---

## Files

| Action | Path |
| --- | --- |
| Create | `src/PBA.Infrastructure/Configuration/FormatPredictorTrackingOptions.cs` |
| Modify | `src/PBA.Infrastructure/Configuration/FormatPredictorOptions.cs` (add `Tracking`) |
| Modify | `src/PBA.Infrastructure/Configuration/FormatPredictorQuotaOptions.cs` (add `BatchGetStatsPerMinute`) |
| Modify | `src/PBA.Infrastructure/Configuration/FormatPredictorOptionsValidator.cs` |
| Modify | `src/PBA.Api/appsettings.json` (one `Quota` key, one `Tracking` block) |
| Create | `src/PBA.Application/Features/FormatPredictor/Tracking/TrackingThresholds.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingOptionsValidationTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingThresholdsMappingTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/OptionsValidationTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorArchitectureTests.cs` |

---

## Done when

- `dotnet build PBA.slnx` succeeds with warnings as errors.
- Every test above passes, and all existing `OptionsValidationTests` behave as before.
- `new FormatPredictorOptions()` validates, and so does the shipped `appsettings.json` block bound through `AddFormatPredictorOptions`.
- Binding the shipped block gives exactly three levels and exactly three epochs; one extra epoch key gives exactly four.
- `ExistenceRecheckDays` fails at `min(ConfirmationDays, MetadataDays, TextDays) - SafetyMarginDays` and passes one below it, with the margin read from config.
- `ToThresholds()` is the only place options become `TrackingThresholds`; its reflection tests fail on a missing or transposed field.
- `SharedSeamTypes` lists `FormatPredictorTrackingOptions`, and the architecture test passes.
- No `appsettings.*.json` file was opened or edited.
