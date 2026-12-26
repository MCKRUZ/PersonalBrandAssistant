# Section 17: Existence sweep, collector order, view-blindness over full passes, status report

## What this section delivers

1. **`ExistenceSweepStep : ICollectorStep`**: refreshes the stored rows of enrolled, non-vanished channels and their non-vanished videos, each row by its own clock, before the 30-day retention clocks delete them. Three kinds of work:
   1. `batchGetStats` (BatchGetStats bucket) for finished videos whose confirmation or metadata is stale;
   2. `channels.list` (Shared) for channels whose confirmation or metadata is stale, through section 16's `ChannelVanishRule`;
   3. `videos.list` (Shared) for videos whose flags or text are stale.
2. **The collector step order**: discovery, tracking, existence sweep, enrolment. `ExistenceSweepStep` is registered after `TrackingStep`; a test pins the order through the real DI container; the `ICollectorStep` doc comment states it; `CollectorDependencyTests` moves from 3 steps to 4.
3. **The two starvation tests at collector level**, through the real `QuotaGuard`: BatchGetStats starved (tracking before sweep) and Shared starved (uploads checks and sweep before enrolment).
4. **View-blindness over full passes**: a source whose video methods throw proves discovery and enrolment never call them; the twin-world test runs about 45 whole collector passes (tracking included) on two worlds differing only in views.
5. **The two Postgres lifecycle tests**: the sweep keeps approved statistics alive and stops keeping them when it stops; an unapproved cohort is deleted on time even while tracked and swept (`Tracking_Unapproved_CohortDeletedOnTime`, left open by section 15 and assigned here by section 16).
6. **The wider status report**: a `TrackingStatusDto` block on `FormatPredictorStatusDto`, and an `EnrolledThenVanished` count on `StratumCountsDto`.

**Depends on:** section 16 (everything named under "Types from earlier sections"), and through it sections 11 to 15.

**Not in this section (done by section 16, do not redo):** switching `EnrolmentEvaluator`, `DiscoveryStep` and `StratumCountsDto.Enrolled` to `EnrolledAt != null`; changing `StratumCountsDto.Vanished` to "vanished and never enrolled"; `Handle_EnrolledThenVanished_CountsEnrolledNotVanished`; registering `TrackingStep`, `VideoSettler`, `ChannelVanishRule`. Section 17 only adds the `EnrolledThenVanished` field and the tracking block.

This is the last section of slice 3. **Slice 3 review stop** after it.

---

## Background you need

- Plan points 1, 2, 3, 8 and 10 of `claude-plan-slice-3.md` (revision 5), the "Status endpoint" list in 3.1, and the tests in 3.5.
- Why the order: tracking's day-14 readings have hard deadlines; the sweep has a hard deadline too (a missed re-check lets a 30-day clock delete data slices 5 and 7 need, including the uploads playlist ID tracking itself depends on). Enrolment is the one step that can wait. Day-14 readings use BatchGetStats, which enrolment never touches, so the order protects them only from the sweep. What the order protects from enrolment is the Shared work: tracking's uploads checks and details, and the sweep's `channels.list` and `videos.list`.
- A quota stop in one bucket stops only that bucket's work; the step carries on with the other bucket.
- Retention (section 15): every limit is applied minus `Retention.SafetyMarginDays` (default 1), so a row goes once its clock is more than 29 days old. Approved statistics survive 36 months only while their own parent (channel or video) has `LastConfirmedAt` within `ConfirmationDays`; null counts as unconfirmed. `ExistenceRecheckDays` (default 25) sits below that, so a working sweep always refreshes first. Unapproved, a channel row lasts 29 days from `FirstFoundAt` and its whole tree cascades with it; nothing the sweep does can extend that.
- Collector (verified): `FormatPredictorCollectorService.RunPassAsync(ct)` is `internal`, returns `CollectorPassOutcome`, skips if disabled, skips if it already ran this quota day (`_lastRunQuotaDay`, in memory), requires a healthy `IRetentionHealth` (a completed `RetentionRun` within 26 h), then runs `scope.ServiceProvider.GetServices<ICollectorStep>()` in registration order; a throwing step is logged and the next one runs.
- DI (verified, `src/PBA.Infrastructure/DependencyInjection.FormatPredictor.cs`, `AddFormatPredictorDependencies(this IServiceCollection, IConfiguration)`): `AddScoped<ICollectorStep, DiscoveryStep>()`, then (section 16) `AddScoped<ICollectorStep, TrackingStep>()`, then `AddScoped<EnrolmentEvaluator>()` and `AddScoped<ICollectorStep>(sp => sp.GetRequiredService<EnrolmentEvaluator>())` (a factory descriptor, `ImplementationType` null). The order test must therefore resolve instances, not read descriptors.
- Status (verified): `GetFormatPredictorStatus.Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader, IRetentionHealth retentionHealth)`, 161 lines, already reports today's use per bucket for every `QuotaBucket` (BatchGetStats included, via `Enum.GetValues<QuotaBucket>()`). So the plan's "today's use per bucket" item needs no new code; a test pins it.

### Types from earlier sections (names are fixed; do not redefine)

- Entities and DbSets (section 11; all on `IAppDbContext` already): `CohortVideos`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`, `CohortVideoSnapshots`, `CohortVideoOutcomes`, `CohortChannelTracking`. Columns used here: `CohortVideo.{Id, VideoId, CohortChannelId, FirstSeenAt, Status, LastConfirmedAt, LastSeenAt, AbsentSince, ConsecutiveMisses, LastConfirmCheckOn, ReappearedAt, PublishTimeMismatch, LikelyShort, Source}`; `CohortVideoMetadata.{CohortVideoId, PublishedAt, DurationSeconds, RefreshedAt, Source}`; `CohortVideoFlags.{MadeForKids, CategoryId, RefreshedAt, Source}`; `CohortVideoText.{Title, RefreshedAt, Source}`; `CohortVideoSnapshot.{CapturedOn, Views, Likes, Comments, CapturedAt, Source}`; `CohortVideoOutcome.{CohortVideoId, Day, Status, Source}`; `CohortChannelTracking.{CohortChannelId, UploadsChecksSucceeded, UploadsChecksFailed, WindowClosedAt, LastChannelCheckOn, Source}`.
- Slice 2: `CohortChannel.{Id, ChannelId, StratumFormatId, Status, FirstFoundAt, EnrolledAt, EvaluationCount, LastConfirmedAt, Source}`; `CohortStatus { Candidate = 0, Deferred = 1, Enrolled = 2, Rejected = 3, Vanished = 4 }`; `CohortChannelMetadata.{CohortChannelId, AccountCreatedAt, UploadsPlaylistId, RefreshedAt, Source}`; `CohortChannelSnapshot`; `ChannelFacts(ChannelId, AccountCreatedAt, Subscribers, VideoCount, UploadsPlaylistId)`; `QuotaDay.For(now)`; `PublicChannelErrorCodes.CodeOf(result)`.
- Enums: `VideoTrackingStatus { Tracking = 0, Finished = 1, Vanished = 2 }`, `ReadingStatus { OnTime = 0, Late = 1, Missing = 2 }`.
- Section 12: `FormatPredictorOptions.Tracking.ToThresholds()` returning `TrackingThresholds(..., EarlyReadingDay, ReadingDay, ..., LikelyShortMaxSeconds, VanishAfterMisses, MinHoursBetweenMisses, ExistenceRecheckDays, ...)` (Application, `Features/FormatPredictor/Tracking/`).
- Section 14: `LikelyShortRule.IsLikelyShort(int? durationSeconds, int maxSeconds)`.
- Section 16 (all in `PBA.Infrastructure.Services.FormatPredictor`):
  - `ChannelVanishRule(ApplicationDbContext db, ILogger<ChannelVanishRule> logger)`: `Task<ChannelCheckOutcome> ApplyAsync(Guid cohortChannelId, ChannelObservation observation, TrackingThresholds t, DateTimeOffset now, CancellationToken ct)`, which sets `LastChannelCheckOn`, applies the two-miss rule, and **saves once, including whatever the caller staged**, then clears the tracker (`SaveFailed` on exception, nothing applied); `Task<CohortChannelTracking> GetOrAddTrackingAsync(CohortChannel, DateTimeOffset now, CancellationToken ct)`.
  - `ChannelObservation { Returned = 0, Omitted = 1 }`; `ChannelCheckOutcome { Seen = 0, MissNotCounted = 1, MissCounted = 2, Vanished = 3, SaveFailed = 4 }`.
  - `MissRule.Counts(lastMissAt, now, minHours)`, `MissRule.Vanishes(misses, vanishAfter)` (used only through `ChannelVanishRule` and tracking's confirm check here).
  - `SplittingBatchCaller.CallAsync<T>(ids, call, idOf, logger, ct)` returning `VideoBatchOutcome<T>(Returned, Omitted, Failed, StopCode)`; `SplittingBatchCaller.IsStop(code)` (`QuotaRefused`, `QuotaExceeded`, `RateLimited`, `NotApproved`). `NotFound` puts every ID in `Omitted`.
  - `VideoSettler` (with static `PublishBasis` and `ApplyDeadlines`): **not used by the sweep** (plan gap 2).
  - `TrackingStep` (`Name => "Tracking"`, `RunAsync` returning `TrackingRunResult`), `TrackingTestHarness`.
  - Section 16 gap 3 "seen" bookkeeping: `LastSeenAt = LastConfirmedAt = now`, `AbsentSince = null`, `ConsecutiveMisses = 0`, `LastMissAt` kept.
- Test infrastructure: `InMemoryContextFactory`, `TestClock`, `TestOptionsMonitor<T>`, `EnrolmentTestHarness` (`Start` 2026-07-15 19:00 UTC, `Fixture(world)`, `Metered(inner)` with real `QuotaGuard` and `PerMinutePacer`), `RecordingPublicChannelDataSource` (`Log`, `ChannelBatches`, `UploadPlaylists`, plus section 13's `StatsBatches`, `DetailsBatches`), `ScriptedPublicChannelDataSource`, `FixturePublicChannelDataSource(world, clock, FixtureSourceBehaviour?)`, `ChannelAnalyticsDbFixture` (Postgres, `CreateContext()`), `RetentionTestData`, `TrackingTestRows`, `FormatPredictorCompositionTests.Configuration(...)`, `RetentionSweeper(ApplicationDbContext, IOptionsMonitor<FormatPredictorOptions>, TimeProvider, ILogger<RetentionSweeper>)` with `SweepAsync(ct)`.

---

## Plan gaps resolved in this section

1. **Sweep selection.** Channels with `EnrolledAt != null && Status != Vanished && Source == source`, and their videos with `Status != Vanished`. `cutoff = now - ExistenceRecheckDays` days. A clock is due when it is **strictly** older than `cutoff`. Candidate, deferred, rejected and vanished rows are never selected.
2. **The sweep's `batchGetStats` covers `Tracking` and `Finished` videos (owner decision, 2026-12-23).** An earlier draft read `Finished` videos only; the owner chose to sweep tracked videos too, so a tracked video whose daily reads were starved past the recheck interval is still confirmed before its data ages out. The sweep still writes no outcome. Its reading is stored like any other, and the outcome it decides is written by tracking's next pass: the stats pass if `SettleBy` is still ahead, the settle pass once it has passed, both of which treat the stored snapshots as the readings. This is the one place a deciding reading is saved before its day row (plan point 4). Nothing is lost: a snapshot is kept at least 29 days, and the next pass comes within a day. With the default 25-day recheck the sweep's reading always falls after `SettleBy`, so it never decides a result; it can only with a recheck interval shorter than about 16 days. The stats answer is applied by the shared `VideoRowWriter.ApplyStats` in both steps, so the answer that creates a tracked video's metadata row sets its deadlines and the over-one-hour mismatch flag whichever step gets it first; a finished video's deadlines are left as they are. Tests: `ExistenceSweepTrackingVideoTests` (stale tracked video read, first answer moves deadlines and flags, later answer never flags, finished deadlines untouched, a due-day reading settles exactly like tracking's own, read-today and absent videos left alone).
3. **Video stats due rule.** `Status != Vanished`, `AbsentSince == null` (pending confirms belong to tracking's confirm check, which refreshes `LastConfirmedAt` when it returns), no snapshot with `CapturedOn == today`, and either: `LastConfirmedAt < cutoff`; or `LastConfirmedAt == null && FirstSeenAt < cutoff`; or the metadata row is missing and `FirstSeenAt < cutoff`; or `metadata.RefreshedAt < cutoff`. Ordered by the oldest due clock (`LastConfirmedAt ?? FirstSeenAt`, or metadata `RefreshedAt` if older), ties by `VideoId` ordinal.
4. **Stats return.** Upsert `CohortVideoMetadata` (`PublishedAt`, `DurationSeconds`, `RefreshedAt = now`, `Source`), set `LikelyShort` from `LikelyShortRule`, add a `CohortVideoSnapshot` only if none exists for `QuotaDay.For(now)` (`CapturedAt = now`), apply section 16's seen bookkeeping. The sweep **never** recomputes deadlines and never sets `PublishTimeMismatch`: the video is finished and its outcomes are written.
5. **Stats omission and failure.** Omitted (including `NotFound`, which `SplittingBatchCaller` maps to all omitted): `AbsentSince ??= now`, no miss counted, no snapshot; tracking's confirm check decides next run (plan 3.1, "Its `batchGetStats` omissions set `AbsentSince` like tracking's"). Failed: nothing written, retried on a later pass.
6. **Flags and text due rule.** Non-vanished videos that **have** a flags row, where `flags.RefreshedAt < cutoff`, or the text row is missing, or `text.RefreshedAt < cutoff`. A video with no flags row is tracking's job (section 16 gap 15) and is never selected. Oldest due clock first.
7. **`videos.list` return and omission.** A return upserts both flags and text from the one call and applies the seen bookkeeping. **An omission writes nothing.** This overrides the earlier checkpoint idea of setting `AbsentSince` here: section 16 treats a details-only omission as no evidence (`DetailsWithheld` test), and setting `AbsentSince` from it would start a confirm check through the same method, which would omit again and count misses against a video `batchGetStats` still returns. The only routes to a video miss stay tracking's.
8. **Channel due rule.** Eligible channels where `LastConfirmedAt` is null or `< cutoff`, or the `CohortChannelMetadata` row is missing or `RefreshedAt < cutoff`; skipped when `CohortChannelTracking.LastChannelCheckOn == today` (tracking already checked it this quota day). Oldest due clock first, ties by `ChannelId` ordinal. One `GetChannelsAsync` per 50 channels.
9. **Channel return, omission, failure.** For each channel in a successful result: stage the refresh exactly as `EnrolmentEvaluator` does (upsert `CohortChannelMetadata` with `AccountCreatedAt`, `UploadsPlaylistId`, `RefreshedAt = now`, `Source`; add a `CohortChannelSnapshot` only if none exists for today; `channel.LastConfirmedAt = now`), then call `vanishRule.ApplyAsync(id, Returned, ...)`, which saves the staged refresh with its own bookkeeping in one save. A channel absent from a successful result: `ApplyAsync(id, Omitted, ...)` (two-miss rule, all-or-nothing channel vanish). A `NotFound` failure means every requested channel was omitted, exactly as section 16 gap 8 treats it (plan risk 3: an empty result and a not-found error are both handled as omission). This matters: after a channel's uploads window closes (day 62), the sweep is its only checker, so in a not-found-mode world a deleted channel would otherwise never be counted. Any other failure (`Upstream`, a stop code, an exception): no observation, nothing written.
10. **Order, batching, stops.** BatchGetStats work first; then Shared: channels, then flags and text (a channel vanish first saves the cost of refreshing its videos). Videos in batches of 50 through `SplittingBatchCaller`, one save per batch, with section 16 gap 17's per-video save fallback (re-stage from the received result, no new call). Channels save per channel through `ChannelVanishRule`. A stop code ends only its bucket's remaining work; the other bucket still runs.
11. **Status block.** All counts filtered by the active `Source`. Definitions:
    - videos by `Status` (`Tracking`, `Finished`, `Vanished`) and `Reappeared` (`ReappearedAt != null`);
    - outcomes by (`Day`, `Status`) with a row for each of `EarlyReadingDay` and `ReadingDay` times the three statuses, zero included, ordered by day then status value;
    - pending confirm checks: `AbsentSince != null && Status != Vanished && LastConfirmCheckOn != CurrentQuotaDay`;
    - exists but returns no stats: `Status != Vanished && LastConfirmedAt != null && FirstSeenAt < start of CurrentQuotaDay` and no `CohortVideoMetadata` row (seen by `videos.list` but never returned by `batchGetStats`). The `FirstSeenAt` guard is needed because section 16 runs stats before registration and details, so every video registered in today's pass ends it confirmed by details with no metadata until tomorrow's stats read. `QuotaDay` lives in Infrastructure, so the reader supplies the instant (`s.QuotaDayStartedAt`, gap 12). Assumption: a missing metadata row is the stored trace of "no stats", since every stats return writes one;
    - poor uploads coverage: tracking rows with `2 * UploadsChecksFailed > UploadsChecksSucceeded + UploadsChecksFailed` (exactly half is not counted; zero checks is not counted);
    - publish-time mismatches: `PublishTimeMismatch == true`;
    - channel tracking open (`WindowClosedAt == null`) and closed;
    - existence backlog per row type, using the sweep's cutoff and channel eligibility and the same non-vanished videos, but absent ones too (their confirm check is tracking's, yet they are still overdue): `VideoConfirmation`, `VideoMetadata`, `VideoFlags`, `VideoText`, `ChannelConfirmation`, `ChannelMetadata`;
    - enrolled then vanished: per stratum on `StratumCountsDto` (`EnrolledAt != null && Status == Vanished`). Not repeated in the tracking block; the total is the sum over strata.
12. **Settings view.** The handler needs `now`, the start of the quota day and the thresholds, so `FormatPredictorSettingsView` gains three trailing positional parameters, `DateTimeOffset Now`, `DateTimeOffset QuotaDayStartedAt` and `TrackingThresholds Tracking`, filled by `FormatPredictorSettingsReader` from its `TimeProvider`, a new `QuotaDay.StartOf(DateOnly day)` (midnight Pacific of that day, as an instant) and `options.Tracking.ToThresholds()`.
13. **Collector test harness.** The step-order, starvation and twin-world tests use the production registrations, not a hand-built step list, so a wrong DI order fails them.

---

## Tests first

Infrastructure tests use `InMemoryContextFactory`, `TestClock`, `TestOptionsMonitor<FormatPredictorOptions>` unless marked Postgres. Fixture IDs only. Lifecycle tests run approved (`DerivedMetricsApproved = true`, `ApprovalReference = "TEST-APPROVAL"`) unless the name says unapproved.

### 0. Harness: `tests/PBA.Infrastructure.Tests/FormatPredictor/CollectorPassHarness.cs` (new)

`internal sealed class CollectorPassHarness`:
- Composition: the one `CollectorDependencyTests` already proves, `services.AddInfrastructureDependencies(FormatPredictorCompositionTests.Configuration(new() { ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=pba_unit_test" }))` (verified: `AddFormatPredictorDependencies` alone does not register `ApplicationDbContext`, `IDbContextFactory<ApplicationDbContext>` or `TimeProvider`; its own doc says they come from `AddInfrastructureDependencies`, which calls it). Then, with `RemoveAll` followed by add, replace exactly:
  - `IDbContextFactory<ApplicationDbContext>`: singleton, the test factory (`InMemoryContextFactory`, or a Postgres factory over `ChannelAnalyticsDbFixture`). Required because `QuotaGuard` is a singleton built over the factory; without this the meter writes its ledger to the real connection string;
  - `ApplicationDbContext`: scoped, `sp => factory.CreateDbContext()`;
  - `TimeProvider`: singleton `TestClock`;
  - `IOptionsMonitor<FormatPredictorOptions>`: singleton `TestOptionsMonitor` (approved by default);
  - `IPublicChannelDataSource`: scoped, `_ => harness.Source`.
  - Step registrations, `IRetentionHealth`, `IFormatDefinitionSource` and `IQuotaGuard` are left as production registers them.
- `Source`: a `RecordingPublicChannelDataSource` wrapping `FixturePublicChannelDataSource(world, clock)`, itself inside the meter (`QuotaGuard` + `PerMinutePacer`), so recorded calls are only those the meter allowed.
- `Task<CollectorPassOutcome> PassAsync()`: seeds a completed `RetentionRun` at `now`, builds a fresh `FormatPredictorCollectorService` from the provider, calls `RunPassAsync`.
- `Task PassDailyAsync(int days, Func<int, Task>? between = null)`: advance 24 h, optional hook (used to run `RetentionSweeper`), pass.
- `Configure(Action<FormatPredictorOptions>)`, `All<T>()`, `Steps()` (resolves `GetServices<ICollectorStep>()` in a scope).

### 1. `CollectorStepOrderTests.cs` (new)
- `Collector_StepOrder_IsDiscoveryTrackingSweepEnrolment`: `Steps()` concrete types equal `[DiscoveryStep, TrackingStep, ExistenceSweepStep, EnrolmentEvaluator]`, and `Name`s equal `["Discovery", "Tracking", "ExistenceSweep", "Enrolment"]`.
- `Collector_PassRunsStepsInOrder`: a pass over a seeded world with one enrolled channel due for everything; the recorded `Log` shows the first video stats call (tracking) before the sweep's stats call, and every Shared call of tracking and the sweep before the first enrolment `channels.list` for a candidate ID.

### 2. `CollectorDependencyTests.cs` (modify)
- `Collector_IsOnlyHostedServiceDependingOnDataSource`: expected set gains `ExistenceSweepStep`; `Assert.Equal(4, ...)` steps. `ChannelVanishRule` still takes no data source.

### 3. `CollectorStarvationTests.cs` (new; real meter)
- `Collector_BatchStatsStarved_TrackingBeforeSweep`: one enrolled channel with a tracked video inside its day-14 tolerance and a `Finished` video with `LastConfirmedAt` 26 days old; `BatchGetStatsDailyCalls = 1`. After one pass: `StatsBatches` has exactly one batch, containing the tracked video and not the finished one; the tracked video has today's snapshot; the finished video's `LastConfirmedAt` is unchanged; the sweep's Shared work still ran (channel `LastConfirmedAt == now` for a channel seeded 26 days stale).
- `Collector_SharedStarved_UploadsAndSweepBeforeEnrolment`: two enrolled channels (each one uploads page), one stale for the sweep, one finished video with stale flags, plus three enrollable candidates. `SharedDailyUnits` set to exactly tracking's uploads units plus the sweep's `channels.list` and `videos.list` units, computed in the arrange step and checked by a guard assertion. After one pass: both uploads checks counted succeeded, the sweep refreshed the channel and the flags, every candidate is still `Candidate` with `EvaluationCount` unchanged, and the Shared ledger shows the bucket closed.

### 4. `ViewBlindnessPassTests.cs` (new; `EnrolmentViewBlindnessTests` stays unchanged)
- `DiscoveryAndEnrolment_NeverCallVideoMethods`: a test double `VideoMethodsForbiddenSource` (new file, delegates search, channels and uploads to the fixture; `GetVideoStatsAsync` and `GetVideoDetailsAsync` increment `VideoCalls` and throw). Run `DiscoveryStep` and `EnrolmentEvaluator` directly for 10 daily passes. Assert `VideoCalls == 0` and at least one channel enrolled (non-vacuous; a thrown call swallowed by a step would still be counted).
- `Enrolment_TwoWorldsDifferingOnlyInViews_IdenticalDecisions_DifferentReadings`: world A from seed 20260715 with `UploadHorizonDays > 0` (60), world B is A with the same `WithScaledViews(977, 0.2)` call `EnrolmentViewBlindnessTests` uses. Two `CollectorPassHarness` instances, approved, 45 daily passes each. Assert equal: every channel's (`ChannelId`, `Status`, `EnrolledAt`, `EvaluationCount`); the enrolment decision rows in write order; the full recorded call `Log`; video rows (`VideoId`, `Status`, `FirstSeenAt`, `SettleBy`, `EarlySettleBy`, `VanishedAt`); outcome rows (`VideoId`, `Day`, `Status`, `AgeHours`). Assert different: snapshot `Views` for at least one (`VideoId`, `CapturedOn`). Non-vacuous: at least one channel enrolled, at least one video registered after enrolment, at least one `OnTime` day-14 outcome, at least one stats call.

### 5. `ExistenceSweepStepTests.cs` (new; drives the step directly)
- `ExistenceSweep_RefreshesEachRowByItsOwnClock`: one finished video with fresh `LastConfirmedAt` but metadata 26 days old (stats requested), one with both fresh (not requested), one with flags 26 days old and fresh text (details requested, stats not), one channel with fresh `LastConfirmedAt` but metadata 26 days old (`channels.list` requested). Each refreshed row's own `RefreshedAt == now`; untouched rows unchanged.
- `ExistenceSweep_CutoffIsStrict`: clock exactly `now - 25 d` not requested; one minute older requested.
- `ExistenceSweep_SkipsCandidatesAndVanishedRows`: stale `Candidate`, `Deferred`, `Rejected` and `Vanished` channels and a stale `Vanished` video of an enrolled channel: no call names any of them.
- `ExistenceSweep_StaleTrackingVideo_StatsRead_ConfirmedAndSnapshotted_NoOutcome` and the rest of `ExistenceSweepTrackingVideoTests`: a `Tracking` video with stale clocks is in the stats batch (gap 2).
- `ExistenceSweep_NoFlagsRow_NotSwept`: a finished video with no flags row is never in a details batch.
- `ExistenceSweep_StatsReturned_SeenBookkeeping_SnapshotOncePerDay`: after a return, `LastConfirmedAt == LastSeenAt == now`, `ConsecutiveMisses == 0`, `LikelyShort` from duration, one snapshot with `CapturedAt == now`; a second sweep the same quota day makes no call; `SettleBy` and `PublishTimeMismatch` unchanged even with `ListedPublishSkew = -1 day`.
- `ExistenceSweep_StatsOmitted_SetsAbsentSince_NoMiss`: theory over both `AllOmittedBatch` modes: `AbsentSince == now`, `ConsecutiveMisses == 0`, no snapshot; a next tracking run issues the confirm check for it.
- `ExistenceSweep_AbsentSinceSet_NotSwept`.
- `ExistenceSweep_DetailsOmitted_WritesNothing` (video in `DetailsWithheldVideoIds`: no `AbsentSince`, flags `RefreshedAt` unchanged).
- `ExistenceSweep_EnrolledChannelOmittedOnce_NotVanished_TwiceVanished`: scripted `GetChannelsAsync` omits the channel; pass 1: tracking `ConsecutiveMisses == 1`, channel `Enrolled`; pass 2 a day later: channel and its non-vanished videos `Vanished` in one save, no outcome written.
- `ExistenceSweep_ChannelsNotFound_CountsAsOmitted` (gap 9): scripted `GetChannelsAsync` returns `NotFound` for a batch of two; both channels get `ConsecutiveMisses == 1` and `AbsentSince == now`; on a second day both vanish. A scripted `Upstream` failure instead counts nothing and leaves `LastChannelCheckOn` unset.
- `ExistenceSweep_ChannelPastUploadsWindow_StillChecked`: a channel with `WindowClosedAt` set and stale `LastConfirmedAt` is requested (the sweep is its only checker).
- `ExistenceSweep_ChannelCheckedByTrackingToday_Skipped` (`LastChannelCheckOn == today`).
- `ExistenceSweep_ChannelReturned_RefreshSavedWithVanishRule` (interceptor sees one save holding metadata, snapshot, `LastConfirmedAt` and tracking `LastChannelCheckOn`).
- `ExistenceSweep_BatchStatsStop_SharedStillRuns` and `ExistenceSweep_SharedStop_StatsAlreadyDone` (scripted `QuotaExceeded`).
- `ExistenceSweep_SaveFailsForOneVideo_OnlyThatVideoSkipped` (interceptor throws on one video's metadata).
- `ExistenceSweep_Batches50_KeyedById` (60 due videos: batches of 50 and 10; scripted source returns reversed order).

### 6. `ExistenceSweepPostgresTests.cs` (new; Postgres, `ChannelAnalyticsDbFixture`)
- `ExistenceSweep_KeepsApprovedStatisticsAlive_StopsWhenSweepStops`: approved; one enrolled channel with a channel snapshot and one finished video with a snapshot, metadata, flags and text, all captured on day 0. Daily for 40 days: `RetentionSweeper.SweepAsync`, then `ExistenceSweepStep.RunAsync`. At day 40 the day-0 snapshots, the metadata, flags and text all exist. Then stop calling the step (retention keeps running) and continue 31 days: the approved snapshots of the video and of the channel are deleted once their parent's `LastConfirmedAt` is past `ConfirmationDays - SafetyMarginDays`; outcome rows stay.
- `Tracking_Unapproved_CohortDeletedOnTime`: unapproved; a `CollectorPassHarness` on Postgres; `between` hook runs `RetentionSweeper.SweepAsync`. Daily passes from discovery. Assert on the last pass before `FirstFoundAt + 29 d` that the enrolled channel, its videos, snapshots and outcomes exist and tracking has run (non-vacuous), and on the first pass after it that none of them exist. Also assert, before the deletion, that the sweep refreshed the enrolled channel at least once (recorded `ChannelBatches` holds a sweep request for it and its `CohortChannelMetadata.RefreshedAt` is later than enrolment): this is what proves a working sweep cannot extend unapproved data. The world and options are chosen so that refresh falls inside 29 days (for example `ExistenceRecheckDays = 10` in this test, set through `Configure`).

### 7. Status tests (Application, `tests/PBA.Application.Tests/FormatPredictor/`)
`GetFormatPredictorStatusHandlerTests.cs` (modify): the `Settings(...)` helper passes `Now` and `Tracking` (default thresholds). New:
The existing `Channel(stratum, status, source)` helper does not set `EnrolledAt` (verified, line 37). Section 16's switch needs it for enrolled rows; if section 16 has not already done so, give the helper an optional `DateTimeOffset? enrolledAt` and pass `Now.AddDays(-2)` wherever an `Enrolled` channel is seeded. Add `Video(channel, status, ...)` and `Tracking(channel, succeeded, failed, windowClosedAt)` helpers. `Now` is the file's existing constant; `CurrentQuotaDay` and `QuotaDayStartedAt` in `Settings(...)` are consistent with it.
- `Handle_EnrolledThenVanished_CountedInOwnField`: stratum with 2 `Enrolled` (with `EnrolledAt`), 1 `Vanished` with `EnrolledAt`, 1 `Vanished` without: `Enrolled == 3`, `Vanished == 1`, `EnrolledThenVanished == 1`.
- `Handle_TrackingVideoCounts_ByStatusAndReappeared`: 3 `Tracking`, 2 `Finished`, 4 `Vanished` of which 1 has `ReappearedAt`: `Videos == (3, 2, 4, 1)`.
- `Handle_OutcomeCounts_AllSixRowsEvenWhenZero`: two day-7 `OnTime`, one day-14 `Late`, nothing else: exactly 6 rows in order (7 OnTime 2, 7 Late 0, 7 Missing 0, 14 OnTime 0, 14 Late 1, 14 Missing 0); with no outcomes at all, still 6 rows of 0.
- `Handle_PendingConfirm_ExcludesCheckedTodayAndVanished`: four videos with `AbsentSince` set: `LastConfirmCheckOn` null (counted), yesterday (counted), today (not), `Vanished` (not): `PendingConfirmChecks == 2`.
- `Handle_ExistsButNoStats_CountsSeenWithoutMetadata`: confirmed, first seen yesterday, no metadata (counted); same with metadata (not); confirmed, first seen today after `QuotaDayStartedAt`, no metadata (not, gap 11); never confirmed (not); `Vanished` (not): `ExistsButNoStats == 1`.
- `Handle_PoorCoverage_StrictlyMoreThanHalfFailed`: tracking rows (succeeded, failed) = (2, 2), (2, 3), (0, 1), (0, 0): `PoorCoverageChannels == 2`.
- `Handle_PublishTimeMismatchAndWindowCounts`: 2 videos with `PublishTimeMismatch`, 1 without; tracking rows with `WindowClosedAt` null, null, set: mismatches 2, open 2, closed 1.
- `Handle_ExistenceBacklog_PerRowType_StrictCutoff_IgnoresCandidatesAndVanished`: for each of the six row types, one row exactly at `Now - 25 d` (not counted) and one a minute older (counted); a stale `Candidate` channel and a stale `Vanished` video add nothing; a stale `Tracking` video is counted in `VideoConfirmation`: every field equals 1 except `VideoConfirmation == 2`.
- `Handle_TrackingCounts_OtherSourceIgnored`: a copy of the `Finished` and outcome rows with `Source = YouTubeApi` changes no count.
- `Handle_QuotaReportsBatchGetStatsBucket`: a ledger entry of 3 units in `BatchGetStats` today: that bucket reports `Used == 3` with the `BatchGetStatsDailyCalls` ceiling (pins the existing per-bucket report).

`tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorSettingsReaderTests.cs` (modify): `Read_MapsNowQuotaDayStartAndTrackingThresholds`.

`tests/PBA.Infrastructure.Tests/FormatPredictor/QuotaDayTests.cs` (modify): `StartOf_IsMidnightPacific_RoundTrips`: for a winter day, the daylight-saving start day and a summer day, `For(StartOf(d)) == d` and `For(StartOf(d).AddTicks(-1)) == d.AddDays(-1)`.

`tests/PBA.Infrastructure.Tests/FormatPredictor/StatusBacklogMatchesSweepTests.cs` (new): `Status_Backlog_MatchesSweepSelection`: on data holding only finished, non-absent videos, the handler's `VideoConfirmation + VideoMetadata` video set and `VideoFlags + VideoText` set equal the IDs the sweep then requests, and the channel backlog equals the channels it requests (guards against the two predicates drifting apart).

`tests/PBA.Api.Tests/Endpoints/FormatPredictorEndpointsTests.cs` (modify): `StatusEndpoint_Returns200_WithOwnDataLabel` also asserts `root.GetProperty("tracking")` exists with an `outcomes` array of 6, and `strata[0]` has `enrolledThenVanished`.

---

## Implementation

### 1. `src/PBA.Infrastructure/Services/FormatPredictor/ExistenceSweepStep.cs` (partial, three files)
`public sealed partial class ExistenceSweepStep(ApplicationDbContext db, IPublicChannelDataSource dataSource, ChannelVanishRule vanishRule, IOptionsMonitor<FormatPredictorOptions> options, TimeProvider timeProvider, ILogger<ExistenceSweepStep> logger) : ICollectorStep`. `Name => "ExistenceSweep"`. `public const int ItemsPerCall = 50;`
- **`ExistenceSweepStep.cs`**: `public async Task<ExistenceSweepRunResult> RunAsync(CancellationToken ct)` plus explicit `ICollectorStep.RunAsync`. Builds a private `SweepState` (now, today, `cutoff`, thresholds via `options.CurrentValue.Tracking.ToThresholds()`, source, counters, the two stop codes). Calls `SweepStatsAsync`; then `SweepChannelsAsync` and, unless Shared stopped, `SweepDetailsAsync`. Logs one summary line. One private `EligibleChannels()` query: `EnrolledAt != null && Status != CohortStatus.Vanished && Source == source`. Clears the change tracker after each save and on failure, as `EnrolmentEvaluator` does.
- **`ExistenceSweepStep.Videos.cs`**: `SweepStatsAsync` (gaps 3 to 5; `SplittingBatchCaller.CallAsync(dataSource.GetVideoStatsAsync)`; per batch `StageStatsAsync`, one save, per-video fallback) and `SweepDetailsAsync` (gaps 6 and 7; `GetVideoDetailsAsync`).
- **`ExistenceSweepStep.Channels.cs`**: `SweepChannelsAsync` (gaps 8 and 9): one `GetChannelsAsync` per 50; a stop code ends Shared work; per channel stage the refresh, then `vanishRule.ApplyAsync`; count `Seen`, `MissCounted`, `Vanished`, `SaveFailed`.

Every method under 50 lines; each file under 400.

### 2. `ExistenceSweepRunResult.cs` (same folder)
`public sealed record ExistenceSweepRunResult(int VideosRefreshed, int VideosOmitted, int VideosFailed, int DetailsRefreshed, int ChannelsSeen, int ChannelMissesCounted, int ChannelsVanished, int ChannelSaveFailures, string? StatsStopCode, string? SharedStopCode)`.

### 3. `ICollectorStep.cs` (modify doc comment)
"One unit of work in a collector pass. Steps run in DI registration order, each in the pass's scope: discovery, tracking, existence sweep, enrolment. The order puts work with hard deadlines before enrolment, the one step that can wait; `Collector_StepOrder_IsDiscoveryTrackingSweepEnrolment` pins it. Register every step as scoped."

### 4. DI: `src/PBA.Infrastructure/DependencyInjection.FormatPredictor.cs`
`services.AddScoped<ICollectorStep, ExistenceSweepStep>();` immediately after the `TrackingStep` line and before the `EnrolmentEvaluator` lines. Update the comment above the block to "Collector steps run in this order within each pass: discovery, tracking, existence sweep, enrolment."

### 5. Application: `src/PBA.Application/Features/FormatPredictor/Queries/FormatPredictorSettingsView.cs`
Append `DateTimeOffset Now, DateTimeOffset QuotaDayStartedAt, TrackingThresholds Tracking` (gap 12). `FormatPredictorSettingsReader` (Infrastructure) fills them. Add `public static DateTimeOffset StartOf(DateOnly day)` to `src/PBA.Infrastructure/Services/FormatPredictor/QuotaDay.cs`, using the same Pacific time zone `For` uses.

### 6. DTOs: `src/PBA.Application/Features/FormatPredictor/Dtos/FormatPredictorStatusDtos.cs`
- `FormatPredictorStatusDto` gains `TrackingStatusDto Tracking` after `Strata`.
- `StratumCountsDto` gains `int EnrolledThenVanished` after `Vanished`.
- New records (this file stays one DTO file, as today):
  - `TrackingStatusDto(TrackedVideosDto Videos, IReadOnlyList<OutcomeCountDto> Outcomes, int PendingConfirmChecks, int ExistsButNoStats, int PoorCoverageChannels, int PublishTimeMismatches, int ChannelTrackingOpen, int ChannelTrackingClosed, ExistenceBacklogDto ExistenceBacklog)`;
  - `TrackedVideosDto(int Tracking, int Finished, int Vanished, int Reappeared)`;
  - `OutcomeCountDto(int Day, ReadingStatus Status, int Count)`;
  - `ExistenceBacklogDto(int VideoConfirmation, int VideoMetadata, int VideoFlags, int VideoText, int ChannelConfirmation, int ChannelMetadata)`.

### 7. `src/PBA.Application/Features/FormatPredictor/Queries/TrackingStatusReader.cs` (new)
`internal static class TrackingStatusReader` with `public static async Task<TrackingStatusDto> ReadAsync(IAppDbContext db, FormatPredictorSettingsView s, DataSource source, CancellationToken ct)`, split into private methods (`VideosAsync`, `OutcomesAsync`, `HealthAsync`, `BacklogAsync`) per gap 11; `cutoff = s.Now.AddDays(-s.Tracking.ExistenceRecheckDays)`. All queries `AsNoTracking`, no navigation properties (joins by key with `Any` subqueries), translatable on both InMemory and Npgsql.

### 8. `GetFormatPredictorStatus.cs` (modify)
Call `TrackingStatusReader.ReadAsync` and pass the block to the DTO; `ReadStrataAsync` fills `EnrolledThenVanished` from section 16's `ChannelRow.EnrolledAt`. The file stays under 400 lines.

---

## Files

| Action | Path |
| --- | --- |
| New | `src/PBA.Infrastructure/Services/FormatPredictor/ExistenceSweepStep.cs`, `ExistenceSweepStep.Videos.cs`, `ExistenceSweepStep.Channels.cs`, `ExistenceSweepRunResult.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/ICollectorStep.cs`, `FormatPredictorSettingsReader.cs`, `QuotaDay.cs` |
| Modify | `src/PBA.Infrastructure/DependencyInjection.FormatPredictor.cs` |
| Modify | `src/PBA.Application/Features/FormatPredictor/Queries/FormatPredictorSettingsView.cs`, `GetFormatPredictorStatus.cs` |
| New | `src/PBA.Application/Features/FormatPredictor/Queries/TrackingStatusReader.cs` |
| Modify | `src/PBA.Application/Features/FormatPredictor/Dtos/FormatPredictorStatusDtos.cs` |
| New | `tests/PBA.Infrastructure.Tests/FormatPredictor/CollectorPassHarness.cs`, `VideoMethodsForbiddenSource.cs`, `CollectorStepOrderTests.cs`, `CollectorStarvationTests.cs`, `ViewBlindnessPassTests.cs`, `ExistenceSweepStepTests.cs`, `ExistenceSweepPostgresTests.cs`, `StatusBacklogMatchesSweepTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/CollectorDependencyTests.cs`, `FormatPredictorSettingsReaderTests.cs`, `QuotaDayTests.cs` |
| Modify | `tests/PBA.Application.Tests/FormatPredictor/GetFormatPredictorStatusHandlerTests.cs` |
| Modify | `tests/PBA.Api.Tests/Endpoints/FormatPredictorEndpointsTests.cs` |

---

## Done when

- Every test above passes; `dotnet build` has no warnings; `dotnet test PBA.slnx` is green, with `EnrolmentViewBlindnessTests` and every slice 1 and 2 test unchanged apart from the edits named here and in section 16.
- The real DI container resolves exactly four steps in the order discovery, tracking, existence sweep, enrolment.
- Both starvation tests pass through the real `QuotaGuard`.
- The twin-world test passes with its non-vacuous checks, and no discovery or enrolment path calls a video method.
- The sweep touches only enrolled, non-vanished channels and their non-vanished videos, never writes an outcome, and never counts a miss except through `ChannelVanishRule`.
- Approved statistics survive while the sweep runs and are deleted on time once it stops; an unapproved cohort is deleted at 29 days.
- `GET` status returns the tracking block and `EnrolledThenVanished`; the backlog matches the sweep's selection.
- Plan gap 2 was settled by the owner at the slice 3 review stop (2026-12-23): the sweep reads stats for tracked videos too.
