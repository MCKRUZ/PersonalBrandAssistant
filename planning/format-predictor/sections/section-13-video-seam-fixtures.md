# Section 13: Video data seam, pacer and fixtures

## What this section delivers

This section gives the data seam its two video methods and makes the fixture world able to answer them. After it is built:

1. **`IPublicChannelDataSource`** has two new methods, with two new records:
   - `GetVideoStatsAsync(ids)` returns `VideoStats`. It is one `videos.batchGetStats` call in the `BatchGetStats` bucket, takes up to 50 IDs, and leaves omitted IDs out.
   - `GetVideoDetailsAsync(ids)` returns `VideoDetails`. It is one `videos.list` unit in the `Shared` bucket, takes up to 50 IDs, and leaves omitted IDs out.
2. **`ApprovalGatedPublicChannelDataSource`** refuses both methods. **`MeteredPublicChannelDataSource`** meters both and writes a ledger row for each call.
3. **`PerMinutePacer`** holds `BatchGetStats` calls to `Quota.BatchGetStatsPerMinute`. It waits **before** the meter enters `QuotaGuard`, so pacing never holds the guard's semaphore and never blocks other buckets.
4. **`FixturePublicChannelDataSource`** answers both methods from the synthetic world. A `FixtureSourceBehaviour` record lets tests choose:
   - whether a batch in which every ID is omitted comes back as an empty list or as a `NotFound` failure (plan point 8, Unverified API behaviour);
   - IDs whose stats are withheld while details still return them (unlisted, premiere or live videos);
   - IDs that both calls withhold (a false omission);
   - IDs that make any batch containing them fail.
5. **The synthetic world** gains, for each video:
   - duration, made-for-kids, category and title;
   - an optional vanish time;
   - a growth curve, so views at age *a* are `final × (1 − e^(−a/τ))`.

   The generator gains an option to schedule uploads after the anchor. Every new trait comes from a **new, separate** seeded random stream. Two pin tests prove that slice 2 worlds, and the fixture's slice 2 answers, are unchanged.
6. **Test doubles.** `ScriptedPublicChannelDataSource` and `RecordingPublicChannelDataSource` implement the two new methods.
7. **Architecture test.** `FormatPredictorArchitectureTests.SharedSeamTypes` gains `VideoStats` and `VideoDetails`.

**Depends on:**
- section 11: the columns that `VideoStats` and `VideoDetails` map onto (its gap 11);
- section 12: `FormatPredictorQuotaOptions.BatchGetStatsPerMinute`, default 600, validated between 1 and 600.

**Blocks:** section 16 (`TrackingStep`, which calls both methods, and its failure-isolation tests, which use the fixture knobs and doubles from here).

**Not in scope:**
- what tracking does with an omission, a miss or a vanish (section 16);
- the sweep (section 17);
- the test that discovery and enrolment never call the video methods (section 17).

---

## Background you need

Slice 3 reads each tracked video's views once a day and records our own derived results. It runs on synthetic `FIXTURE_` data only and makes no live call. Slice 6 builds the live client, which maps `VideosResource.BatchGetStats` and `videos.list`. Nothing here references `Google.Apis`.

**Two plan facts drive the fixture design:**
- **Plan point 8, omissions.** Google documents `batchGetStats` as "intentionally not atomic": a batch can come back missing items with no error. Section 16 therefore sends every omitted ID to a confirm check through `GetVideoDetailsAsync`. Both an **empty result** and a **`NotFound` failure** mean "every requested ID was omitted". Which of the two the live API returns for a batch of deleted IDs is **Unverified**, so the fixture must be able to do both.
- **Plan point 14, the per-minute limit.** Google allows 600 `batchGetStats` calls a minute. The pacer is driven by `TimeProvider`, and tests advance the clock rather than sleep.

**"Vanished" means removed or made private** (plan point 8). With an API key YouTube answers the same way for both (High confidence, to confirm in slice 6). The fixture uses one per-video `VanishedAt` for both cases.

### Types from earlier sections (names are fixed; do not redefine)

These live in `PBA.Application.Common.Interfaces`, in `src/PBA.Application/Common/Interfaces/`:
- `IPublicChannelDataSource` has `DataSource Source`, `SearchVideosAsync`, `GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct)` and `GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct)`.
- `PublicChannelRecords.cs` holds `SearchRequest`, `SearchPage`, `SearchHit`, `ChannelFacts`, `UploadsPage` and `UploadItem(string VideoId, DateTimeOffset VideoPublishedAt)`.
- `PublicChannelErrorCodes` has the codes `QuotaExceeded`, `RateLimited`, `NotApproved`, `QuotaRefused`, `RetentionUnhealthy`, `NotFound` and `Upstream`, plus `Failure<T>(code, detail)` (which throws on an unknown code) and `CodeOf(result)`.
- `IQuotaGuard` has `ReserveAsync(QuotaBucket, string method, int units, DataSource, CancellationToken)` and `CompleteAsync(Guid, QuotaCallOutcome, CancellationToken)`.

`PBA.Domain.Enums.QuotaBucket` is `Shared = 0`, `Search = 1`, `BatchGetStats = 2`.

These live in `PBA.Infrastructure.Services.FormatPredictor`:
- **`QuotaGuard`** holds `private readonly SemaphoreSlim _gate = new(1, 1)` and takes it at the top of `ReserveAsync`. That is the lock the pacer must stay outside (Verified: `QuotaGuard.cs`). `CeilingFor(QuotaBucket.BatchGetStats)` already reads `Quota.BatchGetStatsDailyCalls`.
- **`MeteredPublicChannelDataSource(inner, IQuotaGuard guard, ILogger<...> logger)`** has a private `MeterAsync<T>(bucket, method, units, call, ct)`, which reserves, calls, then completes. Its `OutcomeOf` maps `null` to `Succeeded`, `QuotaExceeded` to `QuotaExceeded`, and **any other code, `NotFound` included, to `Failed`**. Constants: `SearchCost`, `ChannelsCost`, `UploadsCost`. Ledger method names: `"search.list"`, `"channels.list"`, `"playlistItems.list"`.
- **`ApprovalGatedPublicChannelDataSource(inner, IOptionsMonitor<FormatPredictorOptions>)`** has a private `Refusal<T>()` that is checked before any argument is used.
- **`FixturePublicChannelDataSource(SyntheticWorld world, TimeProvider timeProvider)`** has:
  - constants `PageSize = 50` and `MaxChannelIds = 50`;
  - private `Exists(SyntheticChannel, now)`, which is true when the account was created at or before now and the channel has not vanished;
  - a `Page` helper.
- **`PublicChannelDataSourceFactory.Create(sp)`** builds `new MeteredPublicChannelDataSource(new FixturePublicChannelDataSource(...), guard, logger)`. It is registered scoped in `AddFormatPredictorDependencies` (`src/PBA.Infrastructure/DependencyInjection.FormatPredictor.cs`).
- **The synthetic world:**
  - `SyntheticVideo(string VideoId, DateTimeOffset PublishedAt, long Views)` is positional;
  - `SyntheticChannel(..., DateTimeOffset? VanishedAt, IReadOnlyList<SyntheticVideo> Uploads)`;
  - `SyntheticWorld.Generate(spec)` builds `traits = new Random(spec.Seed)` and `views = new Random(unchecked(spec.Seed * 31 + 7))`;
  - `SyntheticWorld.FromChannels`, `WithScaledViews(viewSeed, zeroFraction)` and a private `Validate`;
  - `SyntheticChannelGenerator.Generate(spec, index, traits, views)` and its private `DrawUploads`, which squeezes uploads so that none is after `spec.Anchor`;
  - `SyntheticWorldSpec`, a record with init-only properties.

Test helpers in `tests/PBA.Infrastructure.Tests/FormatPredictor/`:
- `TestClock(start)` has `GetUtcNow`, `SetUtcNow` and `Advance`, and **no timer support**;
- `TestOptionsMonitor<T>`, `InMemoryContextFactory` and `ListLogger<T>`;
- `ScriptedPublicChannelDataSource` (delegates `OnSearch`, `OnGetChannels`, `OnGetUploads`, counters, `DuringCall`, `Sequence<T>`);
- `RecordingPublicChannelDataSource` (with `Log`, `ChannelBatches`, `UploadPlaylists` and `BeforeCall`).

`ApprovalGateTests.AssertEveryDataMethodRefused` reflects over `typeof(IPublicChannelDataSource).GetMethods()` and passes `null` for every non-token argument. It therefore covers both new methods **with no edit** (Verified: `ApprovalGateTests.cs`, lines 24 to 40).

---

## Plan gaps resolved in this section

1. **How a whole-batch not-found is represented.**
   - It is a `Result<IReadOnlyList<...>>` failure with `PublicChannelErrorCodes.NotFound` in `Errors[0]`. No new code is added.
   - **Section 16 treats `NotFound` from either video method as "every requested ID was omitted"** and sends them all to the confirm check, exactly like an empty list.
   - Every other failure code (`Upstream`, `RateLimited`, `QuotaExceeded`, `QuotaRefused`, `NotApproved`) is a failed call and counts no miss.
   - The meter ledgers `NotFound` as `Failed`, as it already does for the uploads call, because Google charges for the call either way.
2. **The all-omitted mode covers both methods.** Plan point 8 applies the empty-versus-not-found split to confirm calls too.
   - One setting, `FixtureSourceBehaviour.AllOmittedBatch`, governs `GetVideoStatsAsync` and `GetVideoDetailsAsync`.
   - A batch in which at least one ID is returned is always a success that lists only the returned IDs, in either mode.
3. **Batch shape.**
   - More than 50 IDs gives `Upstream`, as `channels.list` does. Exactly 50 is allowed.
   - Duplicate IDs are answered once.
   - Results come back in request order, first occurrence. **Callers must key results by `VideoId` and never rely on order**, because the live API makes no order promise that we have verified.
4. **When the pacer counts a call.**
   - A call takes a pacer slot when it is admitted, before the reservation. A reservation the guard then refuses still used a slot. That errs toward going slower and keeps the pacer independent of the guard.
   - Only `BatchGetStats` calls are paced. `Search` and `Shared` calls never touch the pacer.
5. **The pacer is testable without timers.** `TestClock` has no `CreateTimer`, so `Task.Delay(d, timeProvider, ct)` on it would fall back to a real timer and really sleep. The collector and retention service tests rely on that existing behaviour, so `TestClock` is not changed.
   - Instead, the pacer has a public constructor that uses `Task.Delay(d, timeProvider, ct)`.
   - It also has an **internal** constructor that takes the delay as `Func<TimeSpan, CancellationToken, Task>`. Tests pass a delay that records `d` and calls `clock.Advance(d)`.
   - `InternalsVisibleTo PBA.Infrastructure.Tests` already exists, and DI uses public constructors only.
6. **The pacer is a singleton.** The meter is built per pass (the data source is scoped), so a pacer owned by the meter would reset its window every pass. The pacer has its own lock and never uses `QuotaGuard`'s.
7. **The vanish time hides a video everywhere.**
   - A video with `VanishedAt <= now` is left out of:
     - stats and details;
     - uploads pages;
     - search hits;
     - `ChannelFacts.VideoCount`.
   - A video whose channel has vanished is left out the same way.
   - If uploads pages kept listing a vanished video, section 16 would record a reappearance for every real deletion, every day.
   - This changes the slice 2 answers only for worlds with vanishing videos. The generator's `VideoVanishedFraction` defaults to 0 and a hand-built video's `VanishedAt` defaults to null, so no slice 2 world has any. The answer pin test proves it.
8. **`Views` stays the final view count.** `SyntheticVideo.Views` keeps its name and now means the asymptote of the growth curve. `WithScaledViews` already scales only it, so it needs no change, and neither does `EnrolmentViewBlindnessTests`. The new `ViewsAt(now)` method computes the curve with `Math.Floor`, so a reading is never above the final count and never falls as the video ages.
9. **New traits are init-only properties with defaults, not positional parameters.** About six existing `new SyntheticVideo(id, at, views)` calls in tests keep compiling and get sensible defaults. Record equality and `with` cover the new properties automatically.
10. **The new random stream.**
    - It is `extras = new Random(unchecked(spec.Seed * 53 + 19))`, distinct from both existing seeds.
    - It is drawn exactly **seven** times per video, in a fixed order, whether or not each value is used: short or long, duration, made-for-kids, category, τ, vanishes or not, and vanish offset.
    - The `traits` and `views` streams are never drawn more or less than before.
11. **Uploads after the anchor.**
    - A new spec option, `UploadHorizonDays` (default 0), moves the squeeze limit in `DrawUploads` from `Anchor` to `Anchor.AddDays(UploadHorizonDays)`. With 0 the arithmetic is unchanged: `AddDays(0)` gives the same instant.
    - It adds no draws.
    - The fixture already hides uploads whose `PublishedAt > now`, so as the test clock advances, future uploads appear on uploads pages, one pass at a time.
12. **Publish-time mismatch (plan point 7).** `SyntheticVideo.ListedPublishSkew` (`TimeSpan`, default zero) is hand-set and not drawn.
    - The uploads page reports `PublishedAt + ListedPublishSkew`.
    - `GetVideoStatsAsync` reports the true `PublishedAt`.
    - Visibility always uses the true `PublishedAt`.

    This lets section 16 test the `SettleBy` recompute and the mismatch count.
13. **Unlisted, live and false-omission cases are fixture behaviour, not world traits.** `FixtureSourceBehaviour` holds them as immutable ID sets:
    - `StatsWithheldVideoIds`: left out of stats, returned by details, listed on uploads pages. This is the plan's "exists but no stats" case.
    - `DetailsWithheldVideoIds`: left out of details.

    A video in both sets looks deleted to tracking but is still listed on uploads pages, which stages section 16's reappearance test. A test that needs the behaviour to change between passes builds a new source for each pass, since sources are per pass anyway.
14. **Scripted failures.**
    - **ID-keyed failures** use `FixtureSourceBehaviour.FailingVideoIds`. Any stats or details batch that contains one of these IDs returns `Upstream`, so section 16's split test can isolate the bad ID.
    - **Quota and rate stops** (`RateLimited`, `QuotaExceeded`) stay in `ScriptedPublicChannelDataSource`, or come from a low meter ceiling. That keeps the fixture's documented promise that it never simulates quota errors.
15. **Likes and comments in the fixture.**
    - `Likes = ViewsAt / 20`.
    - `Comments = MadeForKids ? null : ViewsAt / 100`.

    This is a fixture choice made so that the nullable paths are exercised. It is **not** a claim about what the live API returns for made-for-kids videos (Unverified; slice 6).
16. **Stale doc comments are corrected in this section**, because they become false:
    - the `IPublicChannelDataSource` summary: "the records it returns deliberately carry no view counts and no titles";
    - the `FixturePublicChannelDataSource` summary: "never reads views";
    - the `SyntheticVideo` and `SyntheticWorld` summaries.

    View-blindness is now kept by **which steps may call** the video methods (section 17's test), not by the shape of the records.

---

## Tests first

Conventions:
- xUnit 2.9.3 and Moq, with names of the form `Method_Scenario_ExpectedResult`.
- No wall clock and no real waits: every pacer test injects its delay.
- `FIXTURE_` IDs only. Warnings are errors.

**Step 0, before any production change.** Write the two pin tests, `SyntheticWorld_Slice2WorldsUnchanged` and `FixtureSource_Slice2Answers_Unchanged`, against the **unchanged** code:
1. Run them once with a placeholder constant and copy the actual hex digests from the failure message.
2. Hard-code the digests and run green.
3. Commit.

These two are pins, not red-first tests. Every later step must keep them green without editing their constants.

### 1. `tests/PBA.Infrastructure.Tests/FormatPredictor/SyntheticWorldTests.cs` (modify)

- **`SyntheticWorld_Slice2WorldsUnchanged`**:
  - Use `Spec(42) with { ChannelCount = 400 }`.
  - Serialise each channel as the existing `Traits(c)` string plus `|` plus its comma-joined `Views`, one line per channel, joined with `\n`.
  - Hash with `SHA256.HashData(Encoding.UTF8.GetBytes(...))` and `Convert.ToHexString`, then compare with the pinned constant.
  - Never use `string.GetHashCode`, which is randomised per process. `Traits` formats with `:O`, which is culture-invariant.
- **`Generate_NewSpecOptions_LeaveSlice2FieldsUntouched`**: compare a world built with `VideoVanishedFraction = 0.5`, `ShortFraction = 0.9` and `MadeForKidsFraction = 0.5` against the default world for the same seed. The `Traits` strings and the `Views` must be equal. This proves the new options read only the new stream. Leave `UploadHorizonDays` at 0, because it moves publish times by design.
- **`Generate_NewTraits_SameSeedSame_AndVaried`**:
  - Two worlds from seed 42 are equal on every new trait.
  - Over 400 channels there are:
    - durations both at or under 180 and over 180;
    - at least one made-for-kids video;
    - at least three distinct `CategoryId` values;
    - every `GrowthTauDays` inside the spec range.
  - Seed 43 differs on the new traits.
- **`Generate_VideoVanishedFraction_DefaultZero_NoneVanish_SetSomeVanish`**:
  - With the default spec, no video has `VanishedAt`.
  - With `0.5`, some do. Each satisfies `PublishedAt < VanishedAt <= PublishedAt + VideoVanishWindowDays`.
- **`Generate_UploadHorizonDays_SchedulesUploadsAfterAnchor`**:
  - With the default spec, no upload is after `Anchor`.
  - With `UploadHorizonDays = 30`, at least one upload is after `Anchor`, and none is after `Anchor + 30 days`.
- **`SyntheticVideo_ViewsAt_FollowsGrowthCurve`**, for a video with final views 10,000 and τ 2 days:
  - 0 before publish and at age 0;
  - 6,321 at age 2 days (`floor(10000 × (1 − e^(−1)))`);
  - never above 10,000;
  - non-decreasing over hourly ages from 0 to 30 days.
- **`WithScaledViews_ScalesFinalOnly_CurveShapeKept`**: twin videos have equal `GrowthTauDays`, `DurationSeconds`, `MadeForKids`, `CategoryId`, `Title`, `VanishedAt` and `ListedPublishSkew`. For a video with factor *k*, `twin.ViewsAt(t)` equals `floor(k × final × (1 − e^(−a/τ)))`. Assert this through `ViewsAt` against the twin's own `Views`, not by recomputing *k*.
- **`FromChannels_InvalidVideoTraits_Throws`**: a theory with three cases, `GrowthTauDays = 0`, `VanishedAt == PublishedAt` and `DurationSeconds = -1`, each throwing `ArgumentException`.

### 2. `tests/PBA.Infrastructure.Tests/FormatPredictor/FixturePublicChannelDataSourceTests.cs` (modify)

Build hand-made worlds with `FromChannels` and a `TestClock`. Use a local `Source(world, behaviour = null)` helper.

- **`FixtureSource_Slice2Answers_Unchanged`** (pin, step 0):
  - Use the world from test 1 and a clock at `Anchor`, then again at `Anchor + 10 days`.
  - Serialise every channel's facts (`GetChannelsAsync` in batches of 50), every uploads page of every channel (all pages), and every query's search results (all pages).
  - SHA-256 the result and compare with the pinned constant.
- **`GetVideoStats_ReturnsCurveViewsAndTruePublishTime`**: for a video published 3 days before now, with final views 9,000, τ 2, duration 95 and `ListedPublishSkew = -1 hour`, the result has `PublishedAt` equal to the true time, `DurationSeconds == 95`, `Views == video.ViewsAt(now)`, `Likes == Views / 20` and `Comments == Views / 100`.
- **`GetVideoStats_MadeForKids_CommentsNull`**.
- **`GetVideoStats_OmitsUnknownFutureVanishedAndVanishedChannel`**: a batch of seven IDs:
  - one live;
  - one unknown;
  - one published one second after now;
  - one with `VanishedAt == now`, which is gone at its own instant;
  - one with `VanishedAt` one second after now, which is still present;
  - one whose channel has vanished;
  - the live ID again, as a duplicate.

  The result is a success holding exactly the live ID and the still-present ID, in request order, and the live ID appears once.
- **`GetVideoDetails_ReturnsTitleFlagsCategory_AndStatsWithheldVideo`**: with `StatsWithheldVideoIds = {X}`, stats for `[X, Y]` return only Y. Details for `[X, Y]` return both, with the configured `Title`, `MadeForKids` and `CategoryId`. X is still listed on its channel's uploads page.
- **`GetVideo_DetailsWithheld_OmittedFromDetailsOnly`**.
- **`GetVideo_AllOmittedBatch_ModeDecidesShape`**: a theory over both methods and both `AllOmittedBatchMode` values, with a batch of three vanished or unknown IDs.
  - `EmptyList` gives a success with 0 items.
  - `NotFound` gives a failure with `CodeOf == NotFound`.
  - In `NotFound` mode, a batch with one present ID is a success with that one item.
- **`GetVideo_MoreThan50Ids_Upstream_Exactly50Allowed`**: a theory over both methods.
- **`GetVideo_BatchContainsFailingId_Upstream_OthersSucceed`**: with `FailingVideoIds = {B}`, `[A, B, C]` fails with `Upstream` on both methods, while `[A]` and `[C]` succeed.
- **`GetUploadsPage_VanishedVideo_NotListed_VideoCountAndSearchExcludeIt`**: a video with `VanishedAt` in the past is absent from the uploads page and from search, and is not counted in `ChannelFacts.VideoCount`. Its sibling is listed.
- **`GetUploadsPage_ListedPublishSkew_ReportsSkewedTime`**: the `UploadItem.VideoPublishedAt` equals `PublishedAt + skew`, and the item appears only once `now >= PublishedAt`.
- **`GetUploadsPage_HorizonWorld_UploadsAppearAsClockAdvances`**: in a generated world with `UploadHorizonDays = 30`, a channel's first-page item count rises between `Anchor` and `Anchor + 30 days`.

### 3. `tests/PBA.Infrastructure.Tests/FormatPredictor/PerMinutePacerTests.cs` (new)

Harness:
- `TestClock` at `2026-07-15T19:00Z`.
- `TestOptionsMonitor<FormatPredictorOptions>` with `Quota.BatchGetStatsPerMinute = 3`.
- A pacer from the internal constructor, whose delay is `(d, ct) => { delays.Add(d); clock.Advance(d); return Task.CompletedTask; }`.

Tests:
- **`WaitAsync_UnderLimit_NoDelay`**: three calls at the same instant record no delay.
- **`WaitAsync_LimitReached_WaitsUntilOldestLeavesWindow`**:
  - Calls at +0 s, +10 s and +20 s, then a fourth at +30 s.
  - The recorded delays are exactly `[30 s]`, and the clock ends at +60 s.
  - A fifth call at +60 s waits 10 s, until +70 s, because the +10 s admission leaves the window at +70 s. A call is in the window while `admittedAt > now − 60 s`.
- **`WaitAsync_WindowSlid_NoDelay`**: three calls, advance 60 s, and three more record no delay.
- **`WaitAsync_LimitReadOnEveryCall`**: after three calls, set the monitor to 5. A fourth call at the same instant records no delay.
- **`WaitAsync_CancelledWhileWaiting_ThrowsAndTakesNoSlot`**:
  - The delay throws `OperationCanceledException` for a cancelled token, and the fourth call throws.
  - Then advance 60 s. Three calls go through with no delay, so the cancelled call did not take a slot.

### 4. `tests/PBA.Infrastructure.Tests/FormatPredictor/MeteredPublicChannelDataSourceTests.cs` (modify)

- Update the `Meter()` helper and the line-197 constructor for the new `pacer` parameter. The helper builds its pacer from the internal constructor with a recording delay on `_clock`, and accepts an optional `perMinute` (default 600) and `stats` daily ceiling (default 5000).

Tests:
- **`Metered_VideoStats_OneBatchGetStatsCallLedgered`**: one ledger row with `Bucket == BatchGetStats`, `Method == "videos.batchGetStats"`, `Units == 1` and `Outcome == Succeeded`. The inner result is returned unchanged, compared by reference.
- **`Metered_VideoDetails_OneSharedUnitLedgered`**: `Bucket == Shared`, `Method == "videos.list"` and `Units == 1`.
- **`Metered_VideoStatsNotFound_LedgerFailed_ResultPassedThrough`**: the scripted inner returns `NotFound`. The caller sees `NotFound`, and the row is `Failed`.
- **`Metered_BatchStatsCeilingReached_InnerNotCalled_SharedStillServed`**: `stats: 1`.
  - The second stats call returns `QuotaRefused` with `VideoStatsCalls == 1`.
  - A `GetVideoDetailsAsync` call still reaches the inner.
- **`Metered_PacerWaiting_NoLedgerRowYet_OtherBucketsProceed`**:
  - `perMinute: 1`, with a delay that returns a `TaskCompletionSource` task the test holds.
  - The first stats call completes.
  - The second stats call's task is not completed, and the ledger still has exactly **one** `videos.batchGetStats` row, which proves the wait happens before the reservation.
  - While it waits, a `GetChannelsAsync` and a `GetVideoDetailsAsync` both complete. This proves the guard's semaphore is not held.
  - Complete the TCS. The second stats call completes, and its row now exists.
- **`Metered_SharedAndSearchCalls_NeverPaced`**: `perMinute: 1`. Five `GetChannelsAsync`, five `GetVideoDetailsAsync` and two `SearchVideosAsync` calls at one instant record no delay.

### 5. Other test files (modify)

- **`FormatPredictorArchitectureTests.cs`**: add `typeof(VideoStats), typeof(VideoDetails)` to `SharedSeamTypes`, next to `typeof(UploadItem)`. Section 12 adds `FormatPredictorTrackingOptions` to the same array. If 12 is already merged, keep both. `PerMinutePacer`, `FixtureSourceBehaviour` and `AllOmittedBatchMode` are in a scanned namespace and are not listed.
- **`ApprovalGateTests.cs`**: no edit. Run it and confirm it passes, now invoking five methods with a strict mock and no inner invocations.
- **`FormatPredictorCompositionTests.cs`** gets **`Composition_PacerIsOneSingleton_SharedByEveryPassScope`**. From a container built by `AddFormatPredictorDependencies` with `Source = Fixture`, two scopes resolve the same `PerMinutePacer` instance, and each scope's `IPublicChannelDataSource` is a `MeteredPublicChannelDataSource` whose `Inner` is a `FixturePublicChannelDataSource`. The composition test already reads `Inner`.

---

## Implementation

### 1. Records: `src/PBA.Application/Common/Interfaces/PublicChannelRecords.cs` (modify)

Append:

```csharp
/// <summary>One videos.batchGetStats item. PublishedAt is the video's own publish time; DurationSeconds is
/// whole seconds. Likes and Comments are null when hidden or disabled.</summary>
public sealed record VideoStats(string VideoId, DateTimeOffset PublishedAt, int DurationSeconds,
    long Views, long? Likes, long? Comments);

/// <summary>One videos.list item: the fields tracking stores as flags and text. No statistics.</summary>
public sealed record VideoDetails(string VideoId, string Title, bool MadeForKids, string CategoryId);
```

Section 11's columns take these types unchanged (`int` duration, `long` views, `long?` likes and comments, `string` category).

### 2. Seam: `src/PBA.Application/Common/Interfaces/IPublicChannelDataSource.cs` (modify)

Add these two methods:

```csharp
/// <summary>At most 50 ids. One call in the BatchGetStats bucket. Not atomic: any id may be left out with
/// no error. A NotFound failure means every requested id was omitted, the same as an empty list.</summary>
Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct);

/// <summary>At most 50 ids. Omitted ids are left out. One unit in the Shared bucket. A NotFound failure
/// means every requested id was omitted.</summary>
Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct);
```

Replace the summary's "deliberately carry no view counts and no titles" sentence. The new wording says that channel and upload records carry neither, that `VideoStats` carries views and `VideoDetails` carries titles, and that only tracking and the sweep may call those two methods.

### 3. Gate: `ApprovalGatedPublicChannelDataSource.cs` (modify)

Two expression-bodied members in the existing pattern: `Refusal<IReadOnlyList<VideoStats>>() ?? inner.GetVideoStatsAsync(ids, ct)`, and the same for details.

### 4. Pacer: `src/PBA.Infrastructure/Services/FormatPredictor/PerMinutePacer.cs` (new)

`public sealed class PerMinutePacer`, with this doc: holds `videos.batchGetStats` calls to `Quota.BatchGetStatsPerMinute` within this process; the meter calls it before the quota guard, so it never holds the guard's lock.

- `public PerMinutePacer(IOptionsMonitor<FormatPredictorOptions> options, TimeProvider timeProvider)` chains to the internal constructor with `(d, ct) => Task.Delay(d, timeProvider, ct)`.
- `internal PerMinutePacer(IOptionsMonitor<FormatPredictorOptions> options, TimeProvider timeProvider, Func<TimeSpan, CancellationToken, Task> delay)`.
- Fields: `private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);`, `private readonly Lock _sync = new();` and `private readonly Queue<DateTimeOffset> _admitted = new();`.
- **`public async Task WaitAsync(CancellationToken ct)`** runs this loop:
  1. `ct.ThrowIfCancellationRequested()`.
  2. Under `_sync`:
     - read `now` and the limit (`options.CurrentValue.Quota.BatchGetStatsPerMinute`);
     - dequeue every admission with `at <= now - Window`;
     - if `_admitted.Count < limit`, enqueue `now` and return;
     - otherwise set `wait = _admitted.Peek() + Window - now`.
  3. Outside the lock, `await delay(wait, ct)`, then loop.

  Never await inside the lock. A cancelled wait throws before it enqueues, so it takes no slot.

### 5. Meter: `MeteredPublicChannelDataSource.cs` (modify)

- Constructor: `(IPublicChannelDataSource inner, IQuotaGuard guard, PerMinutePacer pacer, ILogger<MeteredPublicChannelDataSource> logger)`.
- Constants:
  - `private const int VideoStatsCost = 1; // videos.batchGetStats: one call in the BatchGetStats bucket`
  - `private const int VideoDetailsCost = 1; // videos.list: one unit in the Shared bucket, up to 50 ids`
- `GetVideoStatsAsync` is `MeterAsync(QuotaBucket.BatchGetStats, "videos.batchGetStats", VideoStatsCost, ...)`.
- `GetVideoDetailsAsync` is `MeterAsync(QuotaBucket.Shared, "videos.list", VideoDetailsCost, ...)`.
- In `MeterAsync`, before `guard.ReserveAsync`, add `if (bucket == QuotaBucket.BatchGetStats) { await pacer.WaitAsync(ct); }` with the comment "Paced outside the guard: its semaphore serialises every bucket, so waiting inside it would stall Search and Shared."
- `OutcomeOf` is unchanged.

### 6. Fixture behaviour: two new files in `src/PBA.Infrastructure/Services/FormatPredictor/`

- `AllOmittedBatchMode.cs`: `public enum AllOmittedBatchMode { EmptyList = 0, NotFound = 1 }`. Doc: how a video batch in which every ID is omitted comes back; which one the live API uses is Unverified until slice 6.
- `FixtureSourceBehaviour.cs`: `public sealed record FixtureSourceBehaviour`, with init-only properties:
  - `AllOmittedBatchMode AllOmittedBatch { get; init; } = AllOmittedBatchMode.EmptyList;`
  - `IReadOnlySet<string> StatsWithheldVideoIds { get; init; } = Empty;`
  - `IReadOnlySet<string> DetailsWithheldVideoIds { get; init; } = Empty;`
  - `IReadOnlySet<string> FailingVideoIds { get; init; } = Empty;`
  - `public static FixtureSourceBehaviour Default { get; } = new();`

  `Empty` is a private static `FrozenSet<string>` built with `StringComparer.Ordinal`. Tests build sets with `ToFrozenSet(StringComparer.Ordinal)`.

### 7. Fixture: `FixturePublicChannelDataSource.cs` (modify)

- Constructor: `(SyntheticWorld world, TimeProvider timeProvider, FixtureSourceBehaviour? behaviour = null)`. Store `behaviour ?? FixtureSourceBehaviour.Default`. The factory keeps passing two arguments.
- Add `public const int MaxVideoIds = 50;`.
- Replace the summary's "never reads views" with: it reads a video's views only to answer `GetVideoStatsAsync`, and it never simulates quota errors.
- Add a private `IsPublic(SyntheticChannel c, SyntheticVideo v, DateTimeOffset now)`, true when `Exists(c, now)` and `v.IsPublicAt(now)` are both true. Use it in:
  - `SearchVideosAsync`, replacing the `v.PublishedAt <= now` filter;
  - `GetChannelsAsync`'s `VideoCount`;
  - `GetUploadsPageAsync`.

  The uploads page's `UploadItem` time becomes `v.PublishedAt + v.ListedPublishSkew`. It sorts by that reported time, then by `VideoId`.
- `SyntheticWorld` gains `public (SyntheticChannel Channel, SyntheticVideo Video)? FindVideo(string videoId)`, backed by a third ordinal dictionary built in the constructor. Every world has unique video IDs, which `Validate` already checks.
- `GetVideoStatsAsync` and `GetVideoDetailsAsync` share a private generic `AnswerVideos<T>(ids, withheld, project, ct)`:
  1. Throw if cancelled.
  2. More than `MaxVideoIds` IDs gives `Upstream`.
  3. Any ID in `FailingVideoIds` gives `Upstream` "scripted fixture failure".
  4. Take the distinct IDs in request order, keep those found with `IsPublic` and not in `withheld`, and project each one.
  5. If none are kept, `ids.Count > 0` and the mode is `NotFound`, return `NotFound`. Otherwise return a success.
- Stats projection: `new VideoStats(v.VideoId, v.PublishedAt, v.DurationSeconds, views, views / 20, v.MadeForKids ? null : views / 100)`, with `views = v.ViewsAt(now)`.
- Details projection: `new VideoDetails(v.VideoId, v.Title, v.MadeForKids, v.CategoryId)`.

Keep every method under 50 lines and the file under 400.

### 8. Synthetic video: `SyntheticVideo.cs` (modify)

Keep the positional `(string VideoId, DateTimeOffset PublishedAt, long Views)`. The doc says `Views` is the final count the growth curve approaches, held for the view-blindness and tracking tests.

Add these init-only properties:

| Property | Default |
| --- | --- |
| `int DurationSeconds` | `600` |
| `bool MadeForKids` | `false` |
| `string CategoryId` | `"22"` |
| `string Title` | `$"Synthetic video {VideoId}"` |
| `DateTimeOffset? VanishedAt` | `null` ("removed or made private"; gone at and after this instant) |
| `double GrowthTauDays` | `3.0` |
| `TimeSpan ListedPublishSkew` | `TimeSpan.Zero` |

Add two methods:
- `public bool IsPublicAt(DateTimeOffset now) => PublishedAt <= now && (VanishedAt is null || VanishedAt > now);`
- `public long ViewsAt(DateTimeOffset now)` returns 0 for an age at or below zero. Otherwise it returns `(long)Math.Floor(Views * (1 - Math.Exp(-ageDays / GrowthTauDays)))`, with `ageDays = (now - PublishedAt).TotalDays`.

### 9. Spec: `SyntheticWorldSpec.cs` (modify)

Add documented init-only properties. None of them changes slice 2 output at its default.

| Property | Default | Meaning |
| --- | --- | --- |
| `UploadHorizonDays` | `0` | Uploads may be scheduled up to this many days after `Anchor`; 0 is the slice 2 squeeze |
| `ShortFraction` | `0.4` | Chance a video's duration is 15 to 180 s; otherwise 181 to 1,800 s |
| `MadeForKidsFraction` | `0.05` | |
| `GrowthTauDays` | `(1.0, 6.0)` | Uniform range for τ |
| `VideoVanishedFraction` | `0.0` | Chance a video is removed or made private |
| `VideoVanishWindowDays` | `30` | A vanishing video goes `U(0, window]` days after publish, never at publish |

### 10. Generator: `SyntheticChannelGenerator.cs` and `SyntheticWorld.cs` (modify)

**`SyntheticWorld.Generate`** creates `var extras = new Random(unchecked(spec.Seed * 53 + 19));` beside the two existing streams, with the comment "New slice 3 traits: own stream, so slice 2 draws never move," and passes it to `SyntheticChannelGenerator.Generate(spec, i, traits, views, extras)`. Update the class summary, which says views are held only for the view-blindness test.

**`SyntheticChannelGenerator.Generate`**: leave every existing `traits` and `views` draw where it is.

**`DrawUploads`**: the squeeze uses `var limit = spec.Anchor.AddDays(spec.UploadHorizonDays);` in place of `spec.Anchor`, for both `available` and the clamp. After building each `SyntheticVideo` exactly as now, it applies `WithExtraTraits(video, spec, extras)`.

**New private `WithExtraTraits(SyntheticVideo video, SyntheticWorldSpec spec, Random extras)`** makes the seven draws in this order, each always taken:

```
short = NextDouble() < ShortFraction
seconds = short ? Next(15, 181) : Next(181, 1801)
kids = NextDouble() < MadeForKidsFraction
category = Categories[Next(Categories.Length)]
tau = Min + NextDouble() * (Max - Min)
vanishes = NextDouble() < VideoVanishedFraction
offsetDays = (1 - NextDouble()) * VideoVanishWindowDays
```

It returns `video with { ... }`, setting `Title = $"Synthetic video {n} of channel {index}"` (no draw) and `VanishedAt = vanishes ? PublishedAt.AddDays(offsetDays) : null`.

`Categories` is a private static readonly array: `["1", "10", "20", "22", "24", "27", "28"]`.

**`SyntheticWorld.Validate`** additionally throws `ArgumentException` when:
- `GrowthTauDays <= 0`;
- `DurationSeconds < 0`;
- `VanishedAt <= PublishedAt`.

`WithScaledViews` needs no code change; its doc gains "the growth curve's shape is kept".

### 11. Registration and the factory

- In `AddFormatPredictorDependencies`, after `IQuotaGuard`, add `services.AddSingleton<PerMinutePacer>();` with the comment "Singleton: the per-minute window spans passes."
- `PublicChannelDataSourceFactory.Create` passes `sp.GetRequiredService<PerMinutePacer>()` to the meter.

### 12. Test doubles (modify)

**`ScriptedPublicChannelDataSource`** gains:
- `public Func<IReadOnlyList<string>, Task<Result<IReadOnlyList<VideoStats>>>> OnGetVideoStats { get; set; }`, defaulting to an empty success;
- `OnGetVideoDetails`, the same shape for `VideoDetails`;
- counters `VideoStatsCalls` and `VideoDetailsCalls`;
- the two methods, which count the call, run `DuringCall` and return the delegate's result, like the existing ones.

**`RecordingPublicChannelDataSource`** gains:
- `public List<IReadOnlyList<string>> StatsBatches { get; } = [];` and `DetailsBatches`;
- the two methods, which add the batch, then call `Record("stats", string.Join(",", ids))` or `Record("details", ...)`, then forward.

`BeforeCall` therefore sees the method names `"stats"` and `"details"`.

---

## Files

| Action | Path |
| --- | --- |
| Modify | `src/PBA.Application/Common/Interfaces/PublicChannelRecords.cs` |
| Modify | `src/PBA.Application/Common/Interfaces/IPublicChannelDataSource.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/ApprovalGatedPublicChannelDataSource.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/MeteredPublicChannelDataSource.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/PerMinutePacer.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/AllOmittedBatchMode.cs` |
| Create | `src/PBA.Infrastructure/Services/FormatPredictor/FixtureSourceBehaviour.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/FixturePublicChannelDataSource.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/SyntheticVideo.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/SyntheticWorld.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/SyntheticWorldSpec.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/SyntheticChannelGenerator.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/PublicChannelDataSourceFactory.cs` |
| Modify | `src/PBA.Infrastructure/DependencyInjection.FormatPredictor.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/SyntheticWorldTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/FixturePublicChannelDataSourceTests.cs` |
| Create | `tests/PBA.Infrastructure.Tests/FormatPredictor/PerMinutePacerTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/MeteredPublicChannelDataSourceTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorArchitectureTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorCompositionTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/ScriptedPublicChannelDataSource.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/RecordingPublicChannelDataSource.cs` |
| Unchanged, re-run | `tests/PBA.Infrastructure.Tests/FormatPredictor/ApprovalGateTests.cs` |

Every interface implementer must compile. The compiler, not a search, is the check that none was missed: a build with warnings as errors fails on any class that does not implement the two new methods. The test-local `SampleOffendingService` and `ChannelsLookupStep` only *consume* the interface and need no change.

## Done when

- [ ] Both pin tests were committed green on the unchanged code (step 0) and stay green, with their constants untouched, at the end.
- [ ] Every test above passes under `dotnet test PBA.slnx`, and the build is clean with warnings as errors.
- [ ] `ApprovalGateTests` passes unedited, over five interface methods.
- [ ] The meter ledgers `videos.batchGetStats` in `BatchGetStats` and `videos.list` in `Shared`, one unit each. A paced call has no ledger row while it waits, and other buckets proceed meanwhile.
- [ ] `PerMinutePacer` is one singleton across pass scopes, and no test waits on the wall clock.
- [ ] The fixture produces both all-omitted shapes, stats-only omissions, both-call omissions, ID-keyed `Upstream` failures and skewed uploads-page times, and a vanished video is absent from every answer.
- [ ] The four doc comments named in gap 16 describe the code as it now is.
