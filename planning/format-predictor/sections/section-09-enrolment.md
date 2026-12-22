# Section 09: Enrolment (pure rules and the evaluator)

## What this section delivers

This section decides which discovered channels join the Format Predictor's sample. It has two parts.

1. **`EnrolmentRules`**: a pure, static function in `PBA.Application`. It turns a channel's facts into a verdict, which is an outcome plus a result for every rule. It also has `EnrolmentFacts`, `EnrolmentVerdict`, an `EnrolmentThresholds` value record, and `EnrolmentRejectionLabel`, which derives the named rejection reason from a stored decision.
2. **`EnrolmentEvaluator`**: a scoped service in `PBA.Infrastructure`. It takes due channels in first-found order and fetches their facts through `IPublicChannelDataSource`. It pages uploads only when the rules need them, then writes the metadata, snapshot, decision and status for each channel in **one save per channel**. It caps failed attempts, handles vanished channels, and stops cleanly on quota errors.

It also includes the **view-blindness test**, which is the slice 2 headline guarantee: view counts cannot change who is enrolled.

**Depends on:**
- section 01, the entities and enums;
- section 02, persistence: the `DbSet`s, the unique snapshot index and the cascades;
- section 03, `FormatPredictorEnrolmentOptions`;
- section 04, the seam, its records, the error codes and `SyntheticWorld.WithScaledViews`;
- section 05, `QuotaDay`, the metered composition, the `TestClock`, `InMemoryContextFactory` and `ScriptedPublicChannelDataSource` test helpers, and `AddFormatPredictorDependencies`;
- section 08 (discovery and collector), which creates the `Candidate` rows this section evaluates and runs this section's evaluator as the second step of its daily pass.

**Blocks:** section 10 (status endpoint), which counts the decisions written here and uses `EnrolmentRejectionLabel` to count rejections by reason.

---

## Background you need

PBA (Personal Brand Assistant) is a self-hosted .NET 10 app with one user. The Format Predictor estimates, for about 40 YouTube content formats, how likely a brand-new, small, faceless channel's typical video is to pass 1k, 10k or 100k views by day 14. It does this by following a **fair sample** of genuinely new channels from the day they are found, failures included. Slices 1 and 2 run only on synthetic `FIXTURE_` data. No live YouTube calls exist yet.

**Why enrolment must be view-blind.** The owner's earlier hand analysis failed because it studied winners first. The code that decides who joins the sample therefore must not be able to see view counts:
- `EnrolmentFacts` has no field that can carry a view count, so the rules can't read views;
- the seam's records (`ChannelFacts`, `UploadItem`) carry no views either;
- a twin-world test proves end to end that views change nothing.

Every channel considered is recorded, and every rejection carries a result for every rule.

**Slice 2 "done when"** (this section owns the second and third points):
- tests prove view counts can't affect who is enrolled;
- every rejection is stored with a result for every rule;
- a failing channel can't stall the run or corrupt other rows.

### Types from earlier sections (names are fixed; do not redefine)

Enums in `PBA.Domain.Enums` (section 01), with pinned values:

| Enum | Members |
| --- | --- |
| `CohortStatus` | `Candidate = 0`, `Deferred = 1`, `Enrolled = 2`, `Rejected = 3`, `Vanished = 4` |
| `EnrolmentOutcome` | `Enrolled = 0`, `Rejected = 1`, `Deferred = 2`, `Vanished = 3` |
| `EnrolmentRule` | `Subscribers = 0`, `SubscribersVisible = 1`, `UploadHistoryAffordable = 2`, `StratumCapacity = 3`, `Age = 4`, `MinimumUploads = 5`. Exactly six; never add a pseudo-rule. |
| `RuleResult` | `Passed = 0`, `Failed = 1`, `NotEvaluated = 2` |
| `DataSource` | `Unknown = 0`, `Fixture = 1`, `YouTubeApi = 2` |

`public sealed record EnrolmentReasonResult(EnrolmentRule Rule, RuleResult Result);` is in `PBA.Domain.Enums` and is stored as jsonb in `EnrolmentDecision.Reasons`.

There is deliberately **no rejection-reason enum**. Labels such as `TooOld` are derived from which rules failed plus the outcome; see `EnrolmentRejectionLabel` below.

Entities in `PBA.Domain.Entities.FormatPredictor` (section 01). There are no navigation properties.

- **`CohortChannel`** (key row):
  - init-only: `Id`, `ChannelId`, `StratumFormatId` (the format whose query found it first; that is its sampling stratum), `FirstFoundAt`, `Source`;
  - settable: `Status`, `EnrolledAt`, `AgeAtEnrolmentDays`, `ReusedAccount`, `EvaluationCount`, `NextEvaluationAt`, `LastConfirmedAt`.
- **`EnrolmentDecision`** (append-only; all `init`): `Id`, `CohortChannelId`, `DecidedAt`, `Outcome`, `Reasons`, `RulesVersion` (max 32 characters), `Source`.
- **`CohortChannelMetadata`**:
  - the primary key **is** `CohortChannelId`, and it is init-only;
  - settable: `AccountCreatedAt`, `UploadsPlaylistId`, `RefreshedAt`, `Source`;
  - every column comes from one `channels.list` call, and `RefreshedAt` may be set only when every column was re-read by that same call.
- **`CohortChannelSnapshot`**: `Id`, `CohortChannelId`, `DateOnly CapturedOn`, `long? Subscribers`, `long VideoCount`, `CapturedAt`, `Source`. There is a unique index on `(CohortChannelId, CapturedOn)`, so one row per channel per quota day.

Section 02's cascades: deleting a `CohortChannel` deletes its metadata, snapshots and decisions.

The seam (section 04), in `PBA.Application.Common.Interfaces`:

```csharp
public interface IPublicChannelDataSource
{
    DataSource Source { get; }
    Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct);           // Search bucket
    Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct); // <= 50, Shared
    Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct); // Shared
}
public sealed record ChannelFacts(string ChannelId, DateTimeOffset AccountCreatedAt, long? Subscribers,
                                  long VideoCount, string UploadsPlaylistId);          // no views, no title, by design
public sealed record UploadsPage(IReadOnlyList<UploadItem> Items, string? NextPageToken);
public sealed record UploadItem(string VideoId, DateTimeOffset VideoPublishedAt);    // the VIDEO's publish time
```

- `GetChannelsAsync` **leaves out** unknown and vanished IDs. Leaving an ID out is not an error, and that omission is how a vanished channel shows up.
- Upload pages hold 50 items, newest first, and the last page has a null token.

**Error codes** (section 04, `PublicChannelErrorCodes`):
- A failure carries its code in `Errors[0]`. Read it with `PublicChannelErrorCodes.CodeOf(result)`.
- Branch on the code, never on `FailureType` or on message text.
- The codes are `QuotaExceeded`, `RateLimited`, `NotApproved`, `QuotaRefused`, `RetentionUnhealthy`, `NotFound` and `Upstream`.
- Section 05's meter returns `QuotaRefused` (our ceiling refused) or `QuotaExceeded` (the bucket is closed for the Pacific quota day) **without calling the inner source**. `RateLimited` means that call failed, but the bucket stays open.

**`QuotaDay.For(DateTimeOffset)`** (section 05, `PBA.Infrastructure.Services.FormatPredictor`) returns the `America/Los_Angeles` calendar date. It is the snapshot day.

**Options** (section 03, `PBA.Infrastructure.Configuration.FormatPredictorEnrolmentOptions`, reached as `FormatPredictorOptions.Enrolment` through `IOptionsMonitor<FormatPredictorOptions>`):

| Property | Default | Used for |
| --- | --- | --- |
| `RulesVersion` | `"2026-12-22"` | Stamped on every decision |
| `SubscriberCapAtFirstSight` | 25000 | `Subscribers` rule, first evaluation only (owner decision Q8) |
| `MaxAgeDays` | 120 | `Age` rule (owner decision Q2) |
| `MinimumUploads` | 3 | `MinimumUploads` rule |
| `DeferredRecheckDays` | 7 | `NextEvaluationAt` for a deferred channel |
| `MaxUploadPages` | 10 | `UploadHistoryAffordable`: the cap is `MaxUploadPages × 50` videos |
| `StratumTarget` | 50 | `StratumCapacity` |
| `ReusedAccountGapDays` | 365 | `ReusedAccount` flag |
| `MaxEvaluationAttempts` | 5 | Failed-attempt cap leading to `EvaluationError` |

### The rules, as the owner agreed them

"Days" means **whole elapsed 24-hour periods in UTC**: `(int)((later - earlier).Ticks / TimeSpan.TicksPerDay)`. With that definition, 119 days 23 hours counts as 119.

**Cheap rules** use only `channels.list` data plus PBA's own counts, so they cost no paging:

| Rule | Fails when | Result |
| --- | --- | --- |
| `SubscribersVisible` | the subscriber count is hidden (null) | Rejected. Counted and shown in results. |
| `Subscribers` | count ≥ `SubscriberCapAtFirstSight`, **first evaluation only** | Rejected. On a re-check of a deferred channel this rule is `NotEvaluated`, so a channel is never rejected for growing. |
| `UploadHistoryAffordable` | `VideoCount > MaxUploadPages × 50`, or (once history is supplied) the history was incomplete | Rejected as `AgeUndeterminable`, **without paging** in the first case |
| `StratumCapacity` | the stratum already holds `StratumTarget` enrolled channels | Rejected as `StratumFull`, so over-cap channels are known. Checked before paging because it costs no quota. |

If any cheap rule fails, the channel is rejected immediately. Nothing is paged, and every rule after the failing one is `NotEvaluated`.

**History rules** run only when every cheap rule passes. The evaluator pages uploads newest first to the end, young channels included (usually one page).

| Rule | Fails when | Result |
| --- | --- | --- |
| `Age` | days since the **first public upload** ≥ `MaxAgeDays` | Rejected as `TooOld` |
| `MinimumUploads` | fewer than `MinimumUploads` public uploads | **Deferred** and re-checked weekly. A deferred channel that reaches 120 days without 3 uploads is rejected as `NeverReachedMinimumUploads`, kept separate from `TooOld` so that slice 5 can treat quitters as failures. |

- `ReusedAccount` is set when the account predates the first upload by more than `ReusedAccountGapDays`. It is a flag, never a rejection.
- `AgeAtEnrolmentDays` is stored on enrolment.
- Every decision carries `RulesVersion`.

---

## Plan gaps resolved in this section

Each item below changes what you build. The decisions are final for this section.

1. **Layering.** The plan writes `Evaluate(EnrolmentFacts, EnrolmentOptions, DateTimeOffset)` in `PBA.Application`. But `PBA.Application` references only `PBA.Domain`, and the options class lives in `PBA.Infrastructure`. **Resolution:** add an Application-layer record, `EnrolmentThresholds`, mirroring section 06's `RetentionLimits`. The evaluator maps `FormatPredictorEnrolmentOptions` onto it.

2. **The facts as planned can't drive two rules.** The "first sight only" `Subscribers` rule needs to know whether this is the first evaluation, and `StratumCapacity` needs the stratum's enrolled count. Neither is in the planned record. **Resolution:** `EnrolmentFacts` gains three view-free fields:
   - `bool IsFirstEvaluation`;
   - `int StratumEnrolledCount`;
   - `DateTimeOffset FirstFoundAt` (see item 7).

   First sight means **`Status == Candidate`**, never "the attempt count is 0". A channel that failed once and then succeeds on its second attempt is still at first sight.

3. **Two-phase evaluation.** `Evaluate` runs twice for a channel that passes the cheap rules: once without history, then again with it.
   - **Resolution:** `EnrolmentVerdict.Outcome` is `EnrolmentOutcome?`. It is `null` exactly when `NeedsUploadHistory` is true. That intermediate verdict has the cheap rules `Passed` (or `NotEvaluated` for `Subscribers` on a re-check), the history rules `NotEvaluated`, and it is **never persisted**.
   - A nullable outcome is used instead of a dummy value so that nothing can store a provisional verdict as a real one by mistake.

4. **Failed attempts and the attempt counter.** If the cap counted every attempt, a deferred channel re-checked weekly would reach 5 in about five weeks and be wrongly rejected as `EvaluationError`. Sections 01 and 03 both say "failed attempts".
   - **Resolution:** `EvaluationCount` is incremented on **every** attempt, as planned, and **failed attempts = `EvaluationCount` − the number of `EnrolmentDecision` rows for the channel**.
   - This works because every successful attempt writes exactly one decision.
   - Retention can't break the invariant: a decision's `DecidedAt` is never earlier than its channel's `FirstFoundAt`, and both are on the same Derived clock, so no decision is deleted while its channel survives.
   - When failed attempts reach `MaxEvaluationAttempts`, the channel becomes `Rejected` with every rule `NotEvaluated`. That is the `EvaluationError` shape from section 01.

5. **Failure-path bookkeeping.** `ChangeTracker.Clear()` discards the staged increment along with everything else. **Resolution:** after `Clear()`, a **second, small save** reloads the channel, increments `EvaluationCount`, and at the cap writes the `EvaluationError` decision and status.

6. **Stops are not attempts.** `QuotaRefused`, `QuotaExceeded`, `RateLimited` and `NotApproved` **end the run** with no attempt recorded for the channel in hand.
   - Otherwise channels with long histories, which are more likely to hit the ceiling mid-paging, would be penalised.
   - `NotApproved` is added to the plan's three stop codes. In slice 6, a gate refusal would otherwise count a failed attempt against every channel and reject the whole cohort as `EvaluationError`.

7. **A channel with no public uploads** (it deleted or hid the video it was found by) has no first upload to age from. **Resolution:** the `Age` clock falls back to `FirstFoundAt`. Without that fallback, such a channel would stay `Deferred` for ever.

8. **`TooOld` versus `NeverReachedMinimumUploads`.** Labels must be derivable from the stored reasons alone, so that section 10 can count them. **Resolution:**
   - **On the first evaluation**, `Age` is checked before `MinimumUploads` and short-circuits. A channel whose first upload is already 120 or more days old is `TooOld`, with `MinimumUploads` `NotEvaluated`, whatever its upload count. It was never inside the sample window, so it isn't a quitter.
   - **On a re-check of a deferred channel**, both history rules are evaluated:
     - `Age` failed and `MinimumUploads` failed gives `NeverReachedMinimumUploads`;
     - `Age` failed and `MinimumUploads` passed gives `TooOld`. This happens when the third upload came between weekly re-checks but after day 120. It is rare, and it is the conservative call.

9. **Evaluation order is not enum order.** A hidden count can't be compared with the cap, so `SubscribersVisible` comes first. The fixed order is `SubscribersVisible`, `Subscribers`, `UploadHistoryAffordable`, `StratumCapacity`, `Age`, `MinimumUploads`. `Reasons` is always listed in this order.

10. **`FirstFoundAt` ties are normal**, because one discovery run stamps one time on all its finds. **Resolution:** order by `FirstFoundAt`, then `ChannelId` (ordinal). Never order by `Id`: GUIDs differ between the twin worlds and would break the order assertion.

11. **Upserts.**
    - Metadata is keyed by the channel, so a re-check **updates it in place**, setting all four columns and `RefreshedAt` from the same `channels.list` result.
    - The snapshot day is `QuotaDay.For(now)`. If a snapshot for `(channel, day)` already exists, **add nothing**: the first capture of the day stands. Postgres enforces the unique index and InMemory doesn't, so check with a query.

12. **`NotFound` from upload paging** after `channels.list` has just returned the channel is a **failed attempt**, not `Vanished`. `channels.list` stays the only authority on whether a channel vanished, and the next run's call decides.

13. **A whole `channels.list` batch fails** (any non-stop failure code, or a non-cancellation exception). **Resolution:** record a failed attempt for every channel in the batch, then continue with the next batch. Retrying the same batch each run would stall the queue. The fixture source can only produce this with more than 50 IDs, which the batching prevents.

---

## Tests first

Conventions:
- xUnit 2.9.3, Moq, names in `Method_Scenario_Result` form, Arrange-Act-Assert.
- No wall clock. Use section 05's `TestClock` (`SetUtcNow`, `Advance`). No network.
- The data source in any test is `FixturePublicChannelDataSource` over `SyntheticWorld`, section 05's `ScriptedPublicChannelDataSource`, or a pass-through decorator over one of them.
- Warnings are errors.

### 1. Pure rules: `tests/PBA.Application.Tests/FormatPredictor/EnrolmentRulesTests.cs`

Use a fixed `now` (for example `2026-07-15T12:00Z`) and thresholds equal to the defaults. A small builder, such as `Facts(...)` with named optional arguments over a passing baseline, keeps each test to the one fact it varies. Assert outcomes **and** the full `Reasons` list in evaluation order.

- `Evaluate_CheapRuleFails_NoHistoryNeeded_RestNotEvaluated`: a `[Theory]` with one case per cheap rule (hidden subscribers, 25,000 at first sight, `VideoCount` over the cap, stratum at target). Each case gives:
  - `Outcome == Rejected` and `NeedsUploadHistory == false`;
  - the failing rule `Failed`, every rule before it `Passed`, every rule after it `NotEvaluated`;
  - no history supplied in the facts.
- `Evaluate_VideoCountOverPagingCap_AgeUndeterminableWithoutPaging`: `VideoCount = MaxUploadPages × 50 + 1` with no history gives Rejected and `UploadHistoryAffordable` `Failed`. `VideoCount` exactly at the cap needs history instead.
- `Evaluate_AllPass_Enrolled_AgeRecorded`: history with 5 uploads and the first 30 days ago gives `Enrolled` and `AgeDays == 30`. All six rules are `Passed`.
- `Evaluate_TwoUploads_Deferred`: two uploads with the first 10 days ago gives `Deferred`, `MinimumUploads` `Failed` and `Age` `Passed`.
- `Evaluate_Deferred_Past120Days_NeverReachedMinimumUploads`: a re-check (`IsFirstEvaluation = false`), two uploads, first upload 120 days ago. The result is Rejected with `Age` `Failed` and `MinimumUploads` `Failed`, and `EnrolmentRejectionLabel.Of(...)` gives `NeverReachedMinimumUploads`.
- `Evaluate_FirstSightPast120DaysWithTwoUploads_TooOldNotNeverReached` (added by this section; it pins gap 8): first sight, two uploads, first upload 200 days ago. The result is Rejected, `Age` `Failed`, `MinimumUploads` `NotEvaluated`, and the label is `TooOld`.
- `Evaluate_DeferredChannelGrewPast25000_NotRejectedForSize`: a re-check with 80,000 subscribers and otherwise enrollable history gives `Enrolled`, with `Subscribers` `NotEvaluated`.
- `Evaluate_HiddenSubscribers_Rejected`: `Subscribers = null` gives Rejected, with `SubscribersVisible` `Failed` and the other five `NotEvaluated`. Do this on first sight **and** on a re-check, because visibility is checked every time.
- `Evaluate_OldAccountNewFirstUpload_EnrolledAndFlaggedReused`: the account was created 400 days before a first upload that was 20 days ago, with 4 uploads. The result is `Enrolled` and `ReusedAccount == true`. A 365-day gap gives `false`, because the test is "more than".
- `Evaluate_YoungAccount_StillNeedsHistory_FirstUploadKnownWhenEnrolled`: an account created 10 days ago, passing cheap rules, and no history. The result has `NeedsUploadHistory == true`, `Outcome == null` and history rules `NotEvaluated`, so there is no age shortcut from account age. With history supplied, the result is `Enrolled` and `AgeDays` is measured from the first upload.
- `Evaluate_Boundaries_119And120Days_24999And25000Subs`: a first upload exactly 119 days (and 119 days 23 hours) ago passes `Age`, and exactly 120 days ago fails. 24,999 subscribers passes at first sight, and 25,000 fails.
- `Evaluate_IncompleteHistory_AgeUndeterminable` (added): history supplied with `UploadHistoryComplete = false` gives Rejected, `UploadHistoryAffordable` `Failed`, and the history rules `NotEvaluated`.
- `Evaluate_NoPublicUploads_AgeFromFirstFound` (added; it pins gap 7): a complete history with 0 uploads.
  - With `FirstFoundAt` 10 days ago, the result is `Deferred`.
  - On a re-check with `FirstFoundAt` 120 days ago, the result is `NeverReachedMinimumUploads`.
- `Evaluate_EveryRuleHasAResult`: across every verdict produced in this class (collect them, or run a theory over representative facts, intermediate verdicts included), every `EnrolmentRule` value appears **exactly once** in `Reasons`.
- `EnrolmentFacts_HasNoViewCarryingField`: the single reflection tripwire. It asserts all three of:
  - no public property name contains `"view"` (case-insensitive);
  - every property type is one of `DateTimeOffset`, `DateTimeOffset?`, `long`, `long?`, `int` or `bool`. No collections, no records, and nothing from the seam or `SyntheticVideo`;
  - the property **name set equals a pinned list** of the nine names below, so any new field forces a deliberate edit of this test.
- `RejectionLabel_EachShape_MapsToItsLabel` (added): a theory over every row of the label table below, including `Enrolled`, `Deferred` and `Vanished`, which map to `null`.

### 2. Evaluator: `tests/PBA.Infrastructure.Tests/FormatPredictor/EnrolmentEvaluatorTests.cs`

**Harness.**
- Use `InMemoryContextFactory` (section 05). Build the evaluator's `ApplicationDbContext` from it, and assert through a **separate** context from the same factory.
- Options come from a `Mock<IOptionsMonitor<FormatPredictorOptions>>`.
- The clock is `TestClock`.
- Seed `CohortChannel` rows directly (`Status = Candidate`, `Source = Fixture`, `FIXTURE_` IDs, `FirstFoundAt` set explicitly).
- Where a test needs quota behaviour, wrap the source in a real `MeteredPublicChannelDataSource` over a real `QuotaGuard` on the same factory.
- A small `RecordingPublicChannelDataSource` test decorator (pass-through) logs every call: the method, the IDs or playlist, and the token. Tests 2 and 3 share it.

Tests:

- `Evaluator_ProcessesInFirstFoundOrder_BatchesOf50`: 120 candidates with shuffled insertion order, including ties on `FirstFoundAt`. The recorded `GetChannelsAsync` calls carry 50, 50 and 20 IDs, in `(FirstFoundAt, ChannelId ordinal)` order.
- `Evaluator_ThrowAfterMetadataStaged_NoRowsForThatChannel_LedgerRowsKept_OthersDecided`:
  - Three enrollable candidates over a metered fixture source.
  - A `SaveChangesInterceptor` on the evaluator's context throws when the change set contains a `CohortChannelMetadata` for the middle channel.
  - After the run:
    - the middle channel has no metadata, snapshot or decision rows, `Status == Candidate`, and `EvaluationCount == 1` (the failure-path save);
    - the other two are decided, with all their rows present;
    - the ledger rows for every call, the middle channel's included, are still present (asserted through a fresh context).
- `Evaluator_SameChannelFailsRepeatedly_RejectedAsEvaluationErrorAtMaxAttempts`:
  - `MaxEvaluationAttempts = 3`. The middle channel's uploads call throws every time, through a scripted or decorated source.
  - Run 3 passes. After passes 1 and 2 it is still `Candidate`, with `EvaluationCount` 1 and 2.
  - After pass 3 it is `Rejected` with one decision: `Outcome == Rejected`, all six rules `NotEvaluated`, label `EvaluationError`.
  - It is not picked up in pass 4.
- `Evaluator_DeferredRechecks_DoNotCountAsFailedAttempts` (added; it pins gap 4): `MaxEvaluationAttempts = 2`, with a channel that stays at 2 uploads.
  - Advance 7 days per pass for 5 passes. Every pass writes a `Deferred` decision and `EvaluationCount` reaches 5.
  - The channel is never `EvaluationError`.
- `Evaluator_QuotaRefusedMidBatch_UnprocessedKeepStatus_NextRunResumesFirst`:
  - Shared ceiling set so the run is refused partway through paging the third of five candidates.
  - The run result's `StopCode == QuotaRefused`.
  - Channels 1 and 2 are decided. Channels 3 to 5 keep `Candidate` with `EvaluationCount == 0`, and the third has no rows.
  - Raise the ceiling, or advance past Pacific midnight. The next run's first `GetChannelsAsync` call starts with channel 3.
- `Evaluator_RateLimited_StopsRun_BucketStillOpen`:
  - A scripted inner returns `RateLimited` on the first `GetChannelsAsync`, wrapped in the real meter.
  - The run stops with `StopCode == RateLimited` and no attempts are counted.
  - The ledger row is `Failed`, not `QuotaExceeded`.
  - A second run (scripted to succeed) reaches the inner and decides the channels.
- `Evaluator_NotApproved_StopsRun_NoAttemptsCounted` (added; it pins gap 6): the scripted source returns `NotApproved`. The run stops, and every channel keeps `EvaluationCount == 0`.
- `Evaluator_StratumFull_LaterCandidatesRejected_InFoundOrder_WithoutPaging`:
  - `StratumTarget = 2`, with four enrollable candidates in one stratum plus one in another stratum.
  - The first two are enrolled. The third and fourth are rejected with `StratumCapacity` `Failed`.
  - The recording decorator shows **no** `GetUploadsPageAsync` call for the third and fourth.
  - The other stratum's channel is enrolled.
  - Pre-seeded `Enrolled` rows with a different `Source` don't count toward the target.
- `Evaluator_ChannelDisappears_Vanished_StaysInCounts`:
  - A world channel whose `VanishedAt` falls between two passes; it was `Deferred` after pass 1.
  - After pass 2 it has `Status == Vanished` and a decision with `Outcome == Vanished` and all rules `NotEvaluated`.
  - Its key row and earlier decision still exist. No new metadata or snapshot was written. `LastConfirmedAt` is unchanged from pass 1.
  - Pass 3 doesn't pick it up.
- `Evaluator_UploadsNotFound_IsFailedAttemptNotVanished` (added; it pins gap 12): the scripted uploads call returns `NotFound`. The channel stays `Candidate` with one failed attempt, and no `Vanished` decision is written.
- `Evaluator_SecondEvaluationSameQuotaDay_NoDuplicateSnapshot` (added; it pins gap 11): evaluate a channel to `Deferred`, then reset its `NextEvaluationAt` to now and run again on the same Pacific day.
  - There is still exactly one snapshot for that `CapturedOn`.
  - The metadata row was updated in place, so there is one row and the new `RefreshedAt`.
- `EveryDecision_CarriesRulesVersion`: over a mixed generated world (use the default `SyntheticWorldSpec`), every `EnrolmentDecision` has `RulesVersion` equal to the configured value (set a non-default such as `"test-v9"`) and `Source == Fixture`.

### 3. View blindness: `tests/PBA.Infrastructure.Tests/FormatPredictor/EnrolmentViewBlindnessTests.cs`

- `Enrolment_TwoWorldsDifferingOnlyInViews_ProduceIdenticalDecisions`
  - **Worlds:**
    - world A is `SyntheticWorld.Generate(spec)` for a fixed seed;
    - world B is `worldA.WithScaledViews(viewSeed, zeroFraction: 0.2)`, which scales views by seeded factors from 0 to 1,000 with some zeroed;
    - write both seeds to `ITestOutputHelper` so a failure can be reproduced.
  - **Stores:** two separate InMemory stores (two `InMemoryContextFactory` instances), each seeded with an **identical** `CohortChannel` candidate set built from the world's channels:
    - the same `ChannelId`, `FirstFoundAt` and `StratumFormatId` mapping (query to a fixed GUID per query);
    - `Source = Fixture`.

    Seeding is direct; discovery is not involved.
  - **Coverage:** use `StratumTarget` small enough (for example 3) that `StratumFull` occurs. Run **four passes** per world with the same `TestClock` sequence (advance `DeferredRecheckDays` between passes), so deferred re-checks, vanishing and `NeverReachedMinimumUploads` all occur. If the default spec doesn't produce all of them, set the spec's ranges so it does.
  - **Guard against a vacuous pass:** assert that in world A each of the enrolled, rejected, deferred-at-some-point and vanished sets is non-empty, and that at least one decision has each of `StratumFull`, `AgeUndeterminable` and `NeverReachedMinimumUploads`.
  - **Assert:**
    - identical enrolled, rejected, deferred and vanished channel-ID sets;
    - identical per-channel decision sequences, compared as `(ChannelId, Outcome, Reasons)` in order;
    - identical `AgeAtEnrolmentDays` and `ReusedAccount`;
    - an **identical processing order**: the recording decorators' full call logs are equal. All decisions in a pass share one `DecidedAt`, so timestamps can't show order.

---

## Implementation

### 1. `EnrolmentThresholds`: `src/PBA.Application/Features/FormatPredictor/Enrolment/EnrolmentThresholds.cs`

Namespace `PBA.Application.Features.FormatPredictor.Enrolment` (the same for every Application file in this section).

```csharp
/// <summary>The rule thresholds the pure rules need. Mapped from FormatPredictorEnrolmentOptions by the
/// evaluator, because Application cannot reference Infrastructure (same pattern as RetentionLimits).</summary>
public sealed record EnrolmentThresholds(
    int SubscriberCapAtFirstSight, int MaxAgeDays, int MinimumUploads,
    int MaxUploadPages, int StratumTarget, int ReusedAccountGapDays);
```

### 2. `EnrolmentFacts`: `EnrolmentFacts.cs`

```csharp
/// <summary>Everything the rules may see. Deliberately has no field that could carry a view count;
/// EnrolmentFacts_HasNoViewCarryingField pins the exact property set.</summary>
public sealed record EnrolmentFacts(
    DateTimeOffset AccountCreatedAt, long? Subscribers, long VideoCount,
    DateTimeOffset? FirstUploadAt, long? PublicUploadsSeen, bool UploadHistoryComplete,
    bool IsFirstEvaluation, int StratumEnrolledCount, DateTimeOffset FirstFoundAt);
```

- **History absent** means `PublicUploadsSeen == null`, which is the first phase. **History present** means it is non-null, which may be 0.
- `FirstUploadAt` is the earliest `VideoPublishedAt` seen, or null when there are 0 uploads.
- `IsFirstEvaluation` is `Status == Candidate`.
- `StratumEnrolledCount` is the number of `Enrolled` channels already in this channel's stratum for the active source.
- `FirstFoundAt` is the `Age` fallback clock when there are no public uploads.

### 3. `EnrolmentVerdict`: `EnrolmentVerdict.cs`

```csharp
/// <summary>Outcome is null exactly when NeedsUploadHistory is true: a provisional verdict that the
/// evaluator must never persist. Reasons always holds all six rules, in EnrolmentRules.EvaluationOrder.</summary>
public sealed record EnrolmentVerdict(EnrolmentOutcome? Outcome, IReadOnlyList<EnrolmentReasonResult> Reasons,
                                      int? AgeDays, bool ReusedAccount, bool NeedsUploadHistory);
```

### 4. `EnrolmentRules`: `EnrolmentRules.cs`

```csharp
public static class EnrolmentRules
{
    public const int UploadsPerPage = 50;   // YouTube playlistItems maxResults

    /// The fixed evaluation and reporting order (not enum order: a hidden count can't be compared).
    public static IReadOnlyList<EnrolmentRule> EvaluationOrder { get; }

    public static EnrolmentVerdict Evaluate(EnrolmentFacts facts, EnrolmentThresholds thresholds, DateTimeOffset now);

    /// Reasons for decisions no rule produced: every rule NotEvaluated (EvaluationError and Vanished).
    public static IReadOnlyList<EnrolmentReasonResult> AllNotEvaluated();

    internal static int WholeDays(DateTimeOffset from, DateTimeOffset to);   // whole 24h periods, UTC
}
```

`Evaluate` behaviour. Keep each step a small private method so no method exceeds 50 lines.

1. **`SubscribersVisible`**: `Failed` if `Subscribers is null`.
2. **`Subscribers`**: `NotEvaluated` when `!IsFirstEvaluation`. Otherwise `Failed` if `Subscribers >= SubscriberCapAtFirstSight`.
3. **`UploadHistoryAffordable`**: `Failed` if `VideoCount > MaxUploadPages × UploadsPerPage`, or if history is present and `!UploadHistoryComplete`.
4. **`StratumCapacity`**: `Failed` if `StratumEnrolledCount >= StratumTarget`.
5. At the **first `Failed`** among 1 to 4: Outcome `Rejected`, and every later rule is `NotEvaluated`. `AgeDays` is null and `ReusedAccount` is false.
6. **No history present**: return `Outcome = null` and `NeedsUploadHistory = true`, with `Age` and `MinimumUploads` `NotEvaluated`.
7. **History present**:
   - `ageDays = WholeDays(FirstUploadAt ?? FirstFoundAt, now)`;
   - `reused = FirstUploadAt is not null && WholeDays(AccountCreatedAt, FirstUploadAt.Value) > ReusedAccountGapDays`.
   - `Age` is `Failed` if `ageDays >= MaxAgeDays`. `MinimumUploads` is `Failed` if `PublicUploadsSeen < MinimumUploads`.
   - **First evaluation:** if `Age` failed, the outcome is `Rejected` and `MinimumUploads` is `NotEvaluated`.
   - **Re-check:** both rules are evaluated.
   - Outcome:
     - any `Failed` gives `Rejected`, unless only `MinimumUploads` failed, which gives `Deferred`;
     - all `Passed` gives `Enrolled`.
   - `AgeDays = ageDays`, and `ReusedAccount = reused`.

`Evaluate` never reads the clock itself. `now` is a parameter, so the rules are deterministic.

### 5. `EnrolmentRejectionLabel`: `EnrolmentRejectionLabel.cs`

This is the one place where stored reasons become a named reason. Section 10 counts by it.

```csharp
public static class EnrolmentRejectionLabel
{
    public const string SubscribersHidden = "SubscribersHidden";
    public const string OverSubscriberCap = "OverSubscriberCap";
    public const string AgeUndeterminable = "AgeUndeterminable";
    public const string StratumFull = "StratumFull";
    public const string TooOld = "TooOld";
    public const string NeverReachedMinimumUploads = "NeverReachedMinimumUploads";
    public const string EvaluationError = "EvaluationError";

    /// Null unless outcome is Rejected.
    public static string? Of(EnrolmentOutcome outcome, IReadOnlyList<EnrolmentReasonResult> reasons);
}
```

| Outcome | Reason pattern | Label |
| --- | --- | --- |
| Rejected | `SubscribersVisible` Failed | `SubscribersHidden` |
| Rejected | `Subscribers` Failed | `OverSubscriberCap` |
| Rejected | `UploadHistoryAffordable` Failed | `AgeUndeterminable` |
| Rejected | `StratumCapacity` Failed | `StratumFull` |
| Rejected | `Age` Failed and `MinimumUploads` Failed | `NeverReachedMinimumUploads` |
| Rejected | `Age` Failed, `MinimumUploads` Passed or NotEvaluated | `TooOld` |
| Rejected | no rule Failed (all NotEvaluated) | `EvaluationError` |
| Enrolled, Deferred, Vanished | any | `null` |

### 6. `EnrolmentEvaluator`: `src/PBA.Infrastructure/Services/FormatPredictor/EnrolmentEvaluator.cs`

```csharp
/// <summary>Enrols, defers or rejects due channels in first-found order. Saves once per channel;
/// a failing channel is cleared and recorded as a failed attempt; quota/rate/approval stops end the run.</summary>
public sealed class EnrolmentEvaluator(
    ApplicationDbContext db,
    IPublicChannelDataSource dataSource,
    IOptionsMonitor<FormatPredictorOptions> options,
    TimeProvider timeProvider,
    ILogger<EnrolmentEvaluator> logger)
{
    public const int ChannelsPerCall = 50;
    public Task<EnrolmentRunResult> RunAsync(CancellationToken ct);
}
```

`src/PBA.Infrastructure/Services/FormatPredictor/EnrolmentRunResult.cs`:

```csharp
/// StopCode is null when the run finished its queue; otherwise the PublicChannelErrorCodes value that ended it.
public sealed record EnrolmentRunResult(int Enrolled, int Rejected, int Deferred, int Vanished,
                                        int FailedAttempts, string? StopCode);
```

**Run setup.**
1. Read `now = timeProvider.GetUtcNow()` **once per run** and use it for every decision. Read `opts = options.CurrentValue`, and map `opts.Enrolment` to `EnrolmentThresholds` with a private static method.
2. Let `source = dataSource.Source`. Load the **due list once**, as `AsNoTracking` IDs and channel IDs:
   - `Source == source`;
   - and either `Status == Candidate`, or `Status == Deferred` with `NextEvaluationAt <= now`;
   - ordered by `FirstFoundAt`, then `ChannelId` (ordinal; use `string.CompareOrdinal`-equivalent ordering, applied in memory after the query if the provider can't guarantee it).

   Loading once matters. A channel that fails stays `Candidate`, and re-querying would pick it up again within the same run.
3. Load the stratum counts once: the count of `Enrolled` grouped by `StratumFormatId`, where `Source == source`. Keep it in a local dictionary, and increment an entry **only after** an enrolment's save succeeds.

**Per batch** (chunks of `ChannelsPerCall`, in order):
- Call `GetChannelsAsync(ids, ct)`.
  - If the code is a **stop code** (`QuotaRefused`, `QuotaExceeded`, `RateLimited`, `NotApproved`), return the result with that `StopCode`. No attempts are recorded.
  - Any other failure, or a non-cancellation exception: record a failed attempt for each channel in the batch (gap 13) and continue with the next batch.
- For each due channel in batch order:
  - **Absent from the result:** it vanished (see below).
  - **Present:** evaluate the channel (see below). If that returns a stop code, return at once.

**Evaluate one channel.** Wrap the work in `try`. Every write is staged and committed in **one `SaveChangesAsync` at the end**.
1. Load the tracked `CohortChannel` by `Id`, and increment `EvaluationCount`.
2. Build the facts without history:
   - `IsFirstEvaluation = Status == Candidate`;
   - `StratumEnrolledCount` from the dictionary;
   - `FirstFoundAt` from the row.
3. Upsert the metadata from the `ChannelFacts`: `AccountCreatedAt`, `UploadsPlaylistId`, `RefreshedAt = now`, `Source = source`. Use `FindAsync` by `CohortChannelId`; add the row if it is missing, otherwise set its fields.
4. Add a snapshot only if none exists for `(Id, QuotaDay.For(now))`: `Subscribers`, `VideoCount`, `CapturedOn`, `CapturedAt = now`, `Source`.
5. Set `LastConfirmedAt = now`. The channel was just returned by the API.
6. Call `EnrolmentRules.Evaluate`. If `NeedsUploadHistory`:
   - page `GetUploadsPageAsync` from a null token until the token is null, reading at most `MaxUploadPages` pages. If the cap is reached with a token still set, `UploadHistoryComplete = false`;
   - a stop code returns the stop: `ChangeTracker.Clear()`, no attempt recorded;
   - any other failure code, including `NotFound`, throws a private exception type that goes to the failed-attempt path;
   - compute `FirstUploadAt` (the minimum `VideoPublishedAt`) and `PublicUploadsSeen`, then `Evaluate` again.
7. Apply the final verdict:
   - add an `EnrolmentDecision` (`DecidedAt = now`, `Outcome`, `Reasons`, `RulesVersion = opts.Enrolment.RulesVersion`, `Source = source`);
   - set `Status` (`Enrolled`, `Deferred` or `Rejected`);
   - set `ReusedAccount` from the verdict;
   - on Enrolled: `EnrolledAt = now`, `AgeAtEnrolmentDays = AgeDays`, `NextEvaluationAt = null`;
   - on Deferred: `NextEvaluationAt = now + DeferredRecheckDays`;
   - on Rejected: `NextEvaluationAt = null`.
8. Save. If the outcome was Enrolled, increment the stratum count.
9. `catch (Exception ex) when (ex is not OperationCanceledException)`:
   - log at Error with the channel ID;
   - call `db.ChangeTracker.Clear()`, following `ChannelMetricPollingService`, so the failed channel's staged rows can't be flushed by the next channel's save;
   - record a failed attempt.

**Vanished channel.** Load it tracked, then:
- increment `EvaluationCount`;
- set `Status = Vanished` and `NextEvaluationAt = null`;
- add a decision with `Outcome = Vanished`, `Reasons = EnrolmentRules.AllNotEvaluated()` and `RulesVersion`;
- save.

Write no metadata and no snapshot, and leave `LastConfirmedAt` unchanged. The row stays in every denominator; nothing ever deletes it except retention. Use the same `try`/`Clear` protection, with failure going to the failed-attempt path.

**Record a failed attempt** (gaps 4 and 5). This is a separate, small save:
1. Reload the channel tracked and increment `EvaluationCount`.
2. Compute `failed = EvaluationCount − count of EnrolmentDecisions for this channel`.
3. If `failed >= MaxEvaluationAttempts`:
   - set `Status = Rejected` and `NextEvaluationAt = null`;
   - add a decision with `Outcome = Rejected`, `Reasons = AllNotEvaluated()` and `RulesVersion`. This is the `EvaluationError` shape.
4. Save.
5. If this save throws, log at Error, `Clear()`, and move on. The attempt is lost, which errs toward retrying, never toward a wrong rejection.

**General.**
- Cancellation always propagates.
- Never call `ExecuteUpdate` or `ExecuteDelete`, so the evaluator runs on InMemory in tests.
- The evaluator never reads views. Nothing it touches carries them.
- It doesn't check `Enabled` or retention health; the collector does that before calling it.
- After the run, log the result's counts and stop code at Information.
- Keep each method under 50 lines and the file under 400. Split the batch loop, the channel evaluation, the paging, the verdict application and the failed-attempt path into private methods.

### 7. Registration and wiring

- In `AddFormatPredictorDependencies` (`src/PBA.Infrastructure/DependencyInjection.cs`), add `services.AddScoped<EnrolmentEvaluator>();`.
- It is scoped because it shares the pass scope's `ApplicationDbContext` and `IPublicChannelDataSource` with the discovery step.
- It is not a hosted service, so section 08's "only the collector depends on the data source among hosted services" test is unaffected.
- **Collector seam (section 08).** `FormatPredictorCollectorService` runs discovery, then enrolment, in one pass scope. Its enrolment step is `scope.ServiceProvider.GetRequiredService<EnrolmentEvaluator>().RunAsync(ct)`, called after the discovery step.
  - It runs whatever discovery's stop reason was, because discovery spends the `Search` bucket and enrolment spends `Shared`.
  - If section 08's pass doesn't yet make this call, add it here.
  - The evaluator assumes discovery saved its own work and left nothing staged.

---

## Files

| Action | Path |
| --- | --- |
| Create | `src/PBA.Application/Features/FormatPredictor/Enrolment/EnrolmentThresholds.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Enrolment/EnrolmentFacts.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Enrolment/EnrolmentVerdict.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Enrolment/EnrolmentRules.cs` |
| Create | `src/PBA.Application/Features/FormatPredictor/Enrolment/EnrolmentRejectionLabel.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/EnrolmentEvaluator.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/EnrolmentRunResult.cs` |
| Modify | `src/PBA.Infrastructure/DependencyInjection.cs` (register `EnrolmentEvaluator` in `AddFormatPredictorDependencies`) |
| Modify (only if section 08 left it out) | `src/PBA.Infrastructure/Services/FormatPredictor/FormatPredictorCollectorService.cs` (call the evaluator after discovery) |
| Create | `tests/PBA.Application.Tests/FormatPredictor/EnrolmentRulesTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/RecordingPublicChannelDataSource.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/EnrolmentEvaluatorTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/EnrolmentViewBlindnessTests.cs` |

Section 05's architecture test already scans `PBA.Application.Features.FormatPredictor` and `PBA.Infrastructure.Services.FormatPredictor`. The new types must not reference `IYouTubeApiClient` or any `Google.Apis` type.

## Done when

- [ ] Every test above passes under `dotnet test PBA.slnx`, and the build is clean with warnings as errors.
- [ ] The view-blindness test passes, its non-vacuity assertions hold, and its seeds are logged.
- [ ] `EnrolmentFacts` has exactly the nine pinned properties, and the tripwire passes.
- [ ] Every persisted decision lists all six rules, and every rejection maps to exactly one label.
- [ ] A failing channel leaves no metadata, snapshot or decision rows and doesn't stop the run. Quota, rate and approval stops end the run without counting attempts.
- [ ] `EnrolmentEvaluator` is registered scoped, and the collector calls it after discovery.
