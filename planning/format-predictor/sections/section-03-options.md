# Section 03: FormatPredictor options, validation and startup checks

## What this section delivers

This section adds the configuration for the Format Predictor feature and the code that validates it at startup:

- `FormatPredictorOptions`, with nested `QuotaOptions`, `RetentionOptions`, `EnrolmentOptions` and `DiscoveryOptions`.
- The `FormatPredictorSource` enum.
- `FormatPredictorOptionsValidator` (`IValidateOptions<FormatPredictorOptions>`).
- An `AddFormatPredictorOptions` extension that binds the section with `ValidateOnStart`, plus the call that wires it into the running app.
- A `FormatPredictor` section in `src/PBA.Api/appsettings.json` with every gate off.
- A startup check that the `America/Los_Angeles` time zone resolves on this host.

This is the first validated options class in the repo; no existing options class uses `ValidateOnStart`. The point is that **a bad value stops the app**. It must never quietly keep YouTube data longer than policy allows, and it must never quietly mass-delete history.

## Background you need

PBA is a self-hosted .NET 10 app with one user. The Format Predictor follows a sample of new YouTube channels so it can estimate how likely a content format is to succeed. YouTube's data rules drive almost every option here:

- Other channels' data may be kept **30 days at most**, unless YouTube approves PBA as an audited analytics client. Once approved, statistics and derived data may be kept **up to 36 months**.
- Text (titles) and metadata always stay on the 30-day rule.
- Stored statistics need a check every 30 days that the item still exists.

So two gates default to off:

- `Enabled`: the feature runs at all.
- `DerivedMetricsApproved`: YouTube has approved PBA.

Every retention limit is applied with a **safety margin** (`Retention:SafetyMarginDays`, default 1). The retention sweep (section 06) deletes at *limit minus margin*, so for a 30-day rule it deletes at 29 days. An hourly sweep, or a short outage, therefore never lets data reach day 30.

Quota: the predictor meters its own YouTube calls against ceilings that sit below Google's real limits (section 05 builds the meter). The quota day resets at Pacific midnight. Section 05's `QuotaDay` resolves the IANA zone `America/Los_Angeles` through `TimeZoneInfo`. That depends on the operating system's time-zone data. The prod image is Debian-based `aspnet:10.0`, which should carry it (moderate confidence, not verified), so this section checks it at startup instead of assuming it. `InvariantGlobalization` is not set anywhere in the repo (checked in `Directory.Build.props` and the csproj files), so IANA lookups work on Windows dev machines through ICU.

Repo conventions for options, from existing classes such as `src/PBA.Infrastructure/Configuration/ChannelAnalyticsOptions.cs`:

- `public sealed class XOptions`
- a `public const string SectionName`
- `{ get; init; }` properties with defaults, and gates defaulting to `false`.

Gates are read through `IOptionsMonitor<T>.CurrentValue` on every pass. In prod, settings come from compose environment variables (`FormatPredictor__Enabled` and so on), and those don't reload, so a restart is the real switch. Don't claim otherwise in comments.

Warnings are errors (`Directory.Build.props`). Tests are named `Method_Scenario_Result` and use xUnit 2.9.3 and Moq.

## Dependencies

- **Depends on section-01-domain-model:** only for the `src/PBA.Domain/Enums/` folder convention. This section adds one more enum there, `FormatPredictorSource`. Section 01's ten enums don't include it.
- **Blocks section-05-quota-and-gate:** it reads `Quota`, `Source`, the gates and `QuotaOptions.QuotaTimeZoneId`. Its `AddFormatPredictorDependencies` will call `AddFormatPredictorOptions`; see "Registration".
- **Blocks section-06-retention:** it reads `Retention` and `ConfirmApprovalRevoked`.
- Slice 2 sections (08, 09) read `Enrolment` and `Discovery`. They are defined here so the options class is complete in one place and the startup validation covers it from the start.
- Can run in parallel with sections 02 and 04.

---

## Tests first

File: `tests/PBA.Infrastructure.Tests/FormatPredictor/OptionsValidationTests.cs`.

Each failing case starts from valid defaults (`new FormatPredictorOptions()`) and changes **one** value, so the failure is attributable. Use `with`-style construction through object initialisers; the options use `init` setters.

Construct the validator directly:

- with an `IHostEnvironment` whose `EnvironmentName` is `"Development"` or `"Production"`. Use `Microsoft.Extensions.Hosting.Internal.HostingEnvironment` or a Moq mock;
- with a zone resolver of `TimeZoneInfo.FindSystemTimeZoneById`, or a throwing lambda for the zone test.

Call `validator.Validate(Options.DefaultName, options)` and assert on `ValidateOptionsResult.Failed` and `Failures`.

- `Validate_Defaults_Succeed`: default options, Development environment, real resolver. The result is `Succeeded`.
- `Validate_LimitPlusMarginOver30_Fails`: a `[Theory]` over `Retention.MetadataDays`, `Retention.TextDays`, `Retention.UnapprovedDays` and `Retention.ConfirmationDays`, each set to 31. Each fails with a message that names the setting path (for example `FormatPredictor:Retention:MetadataDays`). Also assert that 30 with margin 1 passes, since that's the default.
- `Validate_ApprovedMonthsOver36_Fails`: `Retention.ApprovedMonths = 37` fails, and 36 passes.
- `Validate_MarginUnder1Day_Fails`: `SafetyMarginDays = 0` fails. Also, a margin equal to or above a day-based clock fails (for example `SafetyMarginDays = 30` with `MetadataDays = 30`), because the cutoff would sit at or after "now" and delete everything.
- `Validate_CeilingAboveGoogleLimit_Fails`: one case per bucket.
  - `SharedDailyUnits = 10_001` fails.
  - `SearchDailyCalls = 101` fails.
  - `BatchGetStatsDailyCalls = 10_001` fails.
  - A ceiling exactly equal to its limit passes.
- `Validate_ApprovedWithoutReference_Fails`: `DerivedMetricsApproved = true` with `ApprovalReference` of `null`, `""` and `"   "` each fails. A real reference passes.
- `Validate_YouTubeApiSourceBeforeSlice6_Fails`: `Source = FormatPredictorSource.YouTubeApi` fails in any environment, with any gates.
- `Validate_EnabledFixtureInProduction_Fails`: `Enabled = true` with `Source = Fixture` fails in Production. The same options pass in Development. `Enabled = false` with `Fixture` passes in Production; the defaults must be valid in prod.
- `Validate_PacificZoneUnresolvable_Fails`: the resolver throws `TimeZoneNotFoundException`, and validation fails with a message naming `America/Los_Angeles`. It must not throw out of `Validate`; catch the exception and turn it into a failure.
- `Defaults_BothGatesOff`: reads the real `src/PBA.Api/appsettings.json` and binds the `FormatPredictor` section.
  - Assert that `Enabled` and `DerivedMetricsApproved` are false and `Source` is `Fixture`.
  - Also assert that the bound values equal `new FormatPredictorOptions()` for every nested setting, so the class defaults and the JSON can't drift apart.
  - Find the file by copying the small `FindAppsettingsPath` helper from `tests/PBA.Infrastructure.Tests/Cutover/CutoverTests.cs`. It's `private` there: walk up from `AppContext.BaseDirectory` until `src/PBA.Api/appsettings.json` exists.
  - Bind with `new ConfigurationBuilder().AddJsonFile(path).Build().GetSection(FormatPredictorOptions.SectionName).Get<FormatPredictorOptions>()`.
- `Startup_InvalidOptions_HostFailsToStart`:
  1. Build a host with `Host.CreateApplicationBuilder()`.
  2. Add in-memory configuration with one bad value (for example `FormatPredictor:Retention:MetadataDays = 45`).
  3. Call `builder.Services.AddFormatPredictorOptions(builder.Configuration)`, then `Build()`.
  4. `await host.StartAsync()` throws `OptionsValidationException`.

  This test targets `AddFormatPredictorOptions` from this section, not section 05's `AddFormatPredictorDependencies`, which doesn't exist yet.

Helper stub inside the test class, if useful:

```csharp
private static FormatPredictorOptionsValidator Validator(string environment = "Development",
    Func<string, TimeZoneInfo>? resolver = null) { /* builds env + validator */ }
```

---

## Implementation

### 1. `FormatPredictorSource` enum

File: `src/PBA.Domain/Enums/FormatPredictorSource.cs`

```csharp
namespace PBA.Domain.Enums;

/// <summary>Which public-channel data source the feature is configured to use.
/// Distinct from DataSource (the per-row provenance), which also has Unknown.</summary>
public enum FormatPredictorSource
{
    Fixture = 1,
    YouTubeApi = 2
}
```

It lives in Domain, not Infrastructure, so the Application-layer status query (section 10) can report the active source. Its values match `DataSource.Fixture` and `DataSource.YouTubeApi`, so mapping between them is a plain cast. Don't reuse `DataSource` for configuration: `Unknown` is not a valid configured source.

### 2. Options classes

Folder: `src/PBA.Infrastructure/Configuration/`. Use one file per class, following the one-class-per-file rule: `FormatPredictorOptions.cs`, `FormatPredictorQuotaOptions.cs`, `FormatPredictorRetentionOptions.cs`, `FormatPredictorEnrolmentOptions.cs` and `FormatPredictorDiscoveryOptions.cs`.

The class names carry the `FormatPredictor` prefix to avoid clashing with other `QuotaOptions`-style names. The property names on the parent are `Quota`, `Retention`, `Enrolment` and `Discovery`, which match the configuration keys.

Every class is `public sealed`, and every property is `{ get; init; }` with the default shown. Initialise nested objects with `= new()`, so a missing JSON sub-section still yields defaults.

**`FormatPredictorOptions`** (`SectionName = "FormatPredictor"`)

| Property | Type | Default | Meaning |
| --- | --- | --- | --- |
| `Enabled` | `bool` | `false` | Feature gate. Retention runs regardless of it (section 06). |
| `DerivedMetricsApproved` | `bool` | `false` | True when YouTube has accepted PBA's "Analytics & Reporting" use case for derived metrics and extended storage. The cross-owner question is asked in the application, but its answer is not a precondition (owner decision, 2026-12-22). Put this text in the property's doc comment. |
| `ApprovalReference` | `string?` | `null` | Required when approved: the date plus the YouTube ticket or email reference. |
| `ConfirmApprovalRevoked` | `bool` | `false` | Lets the retention sweeper apply the unapproved clocks after a previous run saw approval (the downgrade guard, section 06). |
| `Source` | `FormatPredictorSource` | `Fixture` | `YouTubeApi` arrives in slice 6. |
| `Quota` | `FormatPredictorQuotaOptions` | `new()` | |
| `Retention` | `FormatPredictorRetentionOptions` | `new()` | |
| `Enrolment` | `FormatPredictorEnrolmentOptions` | `new()` | |
| `Discovery` | `FormatPredictorDiscoveryOptions` | `new()` | |

**`FormatPredictorQuotaOptions`**

| Property | Default | Meaning |
| --- | --- | --- |
| `SharedDailyUnits` | 4000 | The predictor's ceiling in the shared 10,000-unit bucket. That leaves 6,000 for publishing metadata calls and the analytics poller. |
| `SearchDailyCalls` | 90 | Ceiling for `search.list` calls. |
| `BatchGetStatsDailyCalls` | 5000 | Ceiling for `videos.batchGetStats` (used from slice 3). |
| `SharedGoogleLimit` | 10000 | Google's limit for the bucket, kept in config. |
| `SearchGoogleLimit` | 100 | |
| `BatchGetStatsGoogleLimit` | 10000 | |

Also add `public const string QuotaTimeZoneId = "America/Los_Angeles";`. This is the **single** definition of the zone ID. Section 05's `QuotaDay` and the validator both reference it. Doc comment: Google resets quota at Pacific midnight. The upload pacer's fixed UTC-8 is deliberately not copied, because the ledger aims to be accurate, not late.

**`FormatPredictorRetentionOptions`**

| Property | Default | Meaning |
| --- | --- | --- |
| `SafetyMarginDays` | 1 | Subtracted from every limit; the sweep deletes at limit minus margin. |
| `UnapprovedDays` | 30 | Derived and statistics rows while unapproved. |
| `MetadataDays` | 30 | Metadata refresh clock; approval never lengthens it. |
| `TextDays` | 30 | Text rows (first used in slice 3 or 4); always 30. |
| `ConfirmationDays` | 30 | Approved statistics survive only while the parent's `LastConfirmedAt` is within this window. |
| `ApprovedMonths` | 36 | Derived and statistics rows once approved. |
| `OwnTableDays` | 400 | `QuotaLedgerEntry` and `RetentionRun` age limit. `FormatDefinition` is always kept. |

The 26-hour retention-health threshold (section 05/06) is **not** configurable and does not belong here.

**`FormatPredictorEnrolmentOptions`** (read by section 09)

| Property | Default | Meaning |
| --- | --- | --- |
| `RulesVersion` | `"2026-12-22"` | Stamped on every enrolment decision. Bump it when a rule or threshold changes. |
| `SubscriberCapAtFirstSight` | 25000 | Rejected when the count is at or above this, **on the first evaluation only** (owner decision Q8). |
| `MaxAgeDays` | 120 | Rejected as `TooOld` when the days since the first public upload reach this (owner decision Q2). |
| `MinimumUploads` | 3 | Fewer public uploads means Deferred. |
| `DeferredRecheckDays` | 7 | How often a deferred channel is re-checked (weekly). |
| `MaxUploadPages` | 10 | **Proposed default; the plan gives no number.** A channel with `VideoCount` above `MaxUploadPages × 50` is rejected as `AgeUndeterminable` without paging. Ten pages caps upload paging at 10 shared units per channel (500 videos). A channel whose first upload is under 120 days old rarely has more than 500 public videos. The owner can change it in config. |
| `StratumTarget` | 50 | Channels enrolled per format stratum; over-cap channels are rejected as `StratumFull`. |
| `ReusedAccountGapDays` | 365 | `ReusedAccount` is flagged (never rejected) when the account predates the first upload by more than this. |
| `MaxEvaluationAttempts` | 5 | After this many failed attempts, the channel is rejected as `EvaluationError`. |

**`FormatPredictorDiscoveryOptions`** (read by section 08)

| Property | Default | Meaning |
| --- | --- | --- |
| `PublishedWithinDays` | 7 | `search.list` window: videos published in the last N days, in date order. |

The validator adds no range rules for the Enrolment and Discovery fields. The plan names none, and none of them can extend data retention.

### 3. Validator

File: `src/PBA.Infrastructure/Configuration/FormatPredictorOptionsValidator.cs`

```csharp
public sealed class FormatPredictorOptionsValidator : IValidateOptions<FormatPredictorOptions>
{
    public FormatPredictorOptionsValidator(IHostEnvironment environment,
                                           Func<string, TimeZoneInfo> resolveTimeZone);
    public ValidateOptionsResult Validate(string? name, FormatPredictorOptions options);
}
```

Collect **all** failures into a list and return `ValidateOptionsResult.Fail(failures)`, or `Success` when the list is empty. Each message names the full setting path (for example `"FormatPredictor:Retention:MetadataDays must be <= 30 (policy limit); was 45."`). Keep the method under 50 lines by splitting the checks into small private methods per area: retention, quota, approval, source, zone.

**Rules.** Exactly these, and no others:

1. **The 30-day clocks** (`UnapprovedDays`, `MetadataDays`, `TextDays`, `ConfirmationDays`) must each be `<= 30`.
   - The plan's wording was "a clock plus the margin over 30 days". Read literally, that rejects the default 30/1. So the rule is read as: the configured *limit* may not exceed the 30-day policy limit, and the margin is then subtracted when deleting.
   - Check points: 30 with margin 1 passes, 31 fails, and margin 0 fails under rule 3.
2. **`ApprovedMonths` must be `<= 36`.** It must also be `>= 1`, so the approved cutoff is meaningful.
3. **`SafetyMarginDays` must be `>= 1`**, and strictly less than each day-based clock in rule 1 and `OwnTableDays`. A margin at or above a limit would put the cutoff at or after "now" and mass-delete.
4. **Ceilings:** `SharedDailyUnits <= SharedGoogleLimit`, `SearchDailyCalls <= SearchGoogleLimit` and `BatchGetStatsDailyCalls <= BatchGetStatsGoogleLimit`.
5. **Approval needs a reference:** `DerivedMetricsApproved && string.IsNullOrWhiteSpace(ApprovalReference)` fails.
6. **No live source yet:** `Source == FormatPredictorSource.YouTubeApi` fails unconditionally, with a message saying the live source is not available before slice 6. Do **not** add a "current slice" setting. Slice 6 removes this rule.
7. **No fixtures in prod:** `Enabled && Source == Fixture && environment.IsProduction()` fails, so fixture rows never land in the prod database.
8. **The quota zone must resolve:** call `resolveTimeZone(FormatPredictorQuotaOptions.QuotaTimeZoneId)` inside a `try`. Catch `TimeZoneNotFoundException` and `InvalidTimeZoneException` and add a failure. This check runs on every host, whatever the gates, because section 05's quota clock depends on it.

### 4. Registration

In `src/PBA.Infrastructure/DependencyInjection.cs`, add a public extension method:

```csharp
public static IServiceCollection AddFormatPredictorOptions(
    this IServiceCollection services, IConfiguration configuration)
```

It does the following:

- `services.AddOptions<FormatPredictorOptions>().Bind(configuration.GetSection(FormatPredictorOptions.SectionName)).ValidateOnStart();`
- `services.AddSingleton<IValidateOptions<FormatPredictorOptions>>(sp => new FormatPredictorOptionsValidator(sp.GetRequiredService<IHostEnvironment>(), TimeZoneInfo.FindSystemTimeZoneById));`

The explicit factory means DI never has to resolve a `Func<string, TimeZoneInfo>`. The configuration binder fills `init` properties and nested objects; existing options in the repo already rely on this. Enum values bind from strings (`"Fixture"`).

**Wire it into the real app in this section.** Inside `AddInfrastructureDependencies`, next to the other `services.Configure<...>` calls (around the `ChannelAnalyticsOptions` line), add `services.AddFormatPredictorOptions(configuration);`. Without this, validate-on-start never runs in the app, and the Pacific-zone check never happens on the prod host.

**Handover to section 05:** when section 05 creates `AddFormatPredictorDependencies`, that method calls `AddFormatPredictorOptions` first, and the direct call in `AddInfrastructureDependencies` is replaced by the call to `AddFormatPredictorDependencies`. That leaves exactly one registration of the validator.

The default options are valid in every environment, including Production with `Enabled = false`. Wiring this in therefore changes nothing at runtime unless a bad value is configured or the host lacks time-zone data. Existing tests that build the real host keep passing on a dev machine, because `America/Los_Angeles` resolves there.

### 5. `appsettings.json`

Add this section to `src/PBA.Api/appsettings.json`. The values must equal the class defaults exactly; `Defaults_BothGatesOff` checks this. There is no `ApprovalReference` key.

```json
"FormatPredictor": {
  "Enabled": false,
  "DerivedMetricsApproved": false,
  "ConfirmApprovalRevoked": false,
  "Source": "Fixture",
  "Quota": {
    "SharedDailyUnits": 4000,
    "SearchDailyCalls": 90,
    "BatchGetStatsDailyCalls": 5000,
    "SharedGoogleLimit": 10000,
    "SearchGoogleLimit": 100,
    "BatchGetStatsGoogleLimit": 10000
  },
  "Retention": {
    "SafetyMarginDays": 1,
    "UnapprovedDays": 30,
    "MetadataDays": 30,
    "TextDays": 30,
    "ConfirmationDays": 30,
    "ApprovedMonths": 36,
    "OwnTableDays": 400
  },
  "Enrolment": {
    "RulesVersion": "2026-12-22",
    "SubscriberCapAtFirstSight": 25000,
    "MaxAgeDays": 120,
    "MinimumUploads": 3,
    "DeferredRecheckDays": 7,
    "MaxUploadPages": 10,
    "StratumTarget": 50,
    "ReusedAccountGapDays": 365,
    "MaxEvaluationAttempts": 5
  },
  "Discovery": {
    "PublishedWithinDays": 7
  }
}
```

Don't touch compose files or `.env`. No flag flips, and no deploy, without the owner's go-ahead. The live API key (`Publishing:YouTube:ApiKey`) is not read in this slice.

---

## Files

| Action | Path |
| --- | --- |
| Create | `src/PBA.Domain/Enums/FormatPredictorSource.cs` |
| Create | `src/PBA.Infrastructure/Configuration/FormatPredictorOptions.cs` |
| Create | `src/PBA.Infrastructure/Configuration/FormatPredictorQuotaOptions.cs` |
| Create | `src/PBA.Infrastructure/Configuration/FormatPredictorRetentionOptions.cs` |
| Create | `src/PBA.Infrastructure/Configuration/FormatPredictorEnrolmentOptions.cs` |
| Create | `src/PBA.Infrastructure/Configuration/FormatPredictorDiscoveryOptions.cs` |
| Create | `src/PBA.Infrastructure/Configuration/FormatPredictorOptionsValidator.cs` |
| Modify | `src/PBA.Infrastructure/DependencyInjection.cs` (add `AddFormatPredictorOptions`, and call it from `AddInfrastructureDependencies`) |
| Modify | `src/PBA.Api/appsettings.json` (add the `FormatPredictor` section) |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/OptionsValidationTests.cs` |

## Done when

- All 11 tests above pass, along with the rest of `dotnet test PBA.slnx`. Warnings are errors.
- The API starts locally with the default configuration, which proves validate-on-start passes with the real `appsettings.json` and the real zone lookup.
- Setting `FormatPredictor__Retention__MetadataDays=45` makes startup fail with an `OptionsValidationException` naming that setting. Check this once by hand, then remove the variable.
