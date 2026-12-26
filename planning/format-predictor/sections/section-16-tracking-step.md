# Section 16: Tracking step (daily reads, confirm checks, uploads, settling)

## What this section delivers

1. **`TrackingStep : ICollectorStep`**, the daily tracking run for every enrolled, non-vanished channel, in this fixed order:
   1. stats reads (BatchGetStats bucket), most urgent first;
   2. Shared-bucket work: confirm checks, pending channel checks, uploads checks with new-video registration, channel checks queued by this run's uploads checks, missing details;
   3. the deadline settle pass (no API calls).
2. **`VideoSettler`**: writes a (video, day) outcome row from a reading list, or `Missing` at the deadline, only if the row does not exist yet; sets `Finished`; owns the deadline and publish-basis arithmetic.
3. **`ChannelVanishRule`**: the one routine that applies an enrolled channel's existence observation (seen or omitted), with the two-miss rule and the all-or-nothing channel vanish. It makes no API call, so section 17's sweep reuses it.
4. **`MissRule`**: the shared "does this miss count" rule for videos and channels.
5. **`TrackingPlanner`**: pure ordering of stats reads, uploads checks and details fetches.
6. **`SplittingBatchCaller`**: one call-with-retry-and-split helper for both video methods.
7. **The "was enrolled" switch** in slice 2: `EnrolmentEvaluator`, `DiscoveryStep` and `GetFormatPredictorStatus` count `EnrolledAt != null`, with a test that a vanished enrolled channel frees no slot.
8. **DI**: `TrackingStep` registered as a scoped `ICollectorStep` **between** `DiscoveryStep` and `EnrolmentEvaluator`; `CollectorDependencyTests` moves from 2 steps to 3.

**Depends on:** section 11 (entities), 12 (`TrackingThresholds`), 13 (video seam, fixture knobs, test doubles), 14 (`DayReading`, `ViewLevels`, `ViewCountEpoch`, `LikelyShortRule`), 15 (retention, which reads `LastConfirmedAt` and `Status`).

**Not in this section (section 17):** `ExistenceSweepStep`; the `ICollectorStep` doc comment and the order test `Collector_StepOrder_IsDiscoveryTrackingSweepEnrolment`; the step count 3 to 4; `Collector_SharedStarved_UploadsAndSweepBeforeEnrolment`; the twin-world test over full passes; `DiscoveryAndEnrolment_NeverCallVideoMethods`; the collector-level `Tracking_Unapproved_CohortDeletedOnTime` (section 15 left it open; section 17 owns it); every new status DTO field, including "enrolled then vanished".

---

## Background you need

- Plan points 5 to 9 and 3.2 to 3.3 of `claude-plan-slice-3.md` (revision 5) are the rules. Q9 is decided (day 14: on time 14 to 15 days, late 15 to 16, missing past 16). Q11 (same tolerance at day 7) and Q10 (median) are **open**: nothing here depends on Q10, and Q11 is only the value of `LateToleranceDays` applied to day 7, so a different owner answer changes config or one argument, not structure.
- Results and disappearances are recorded separately. A vanish writes no outcome; an outcome never waits for a vanish. Slice 5 combines them from `AbsentSince`, `VanishedAt` and `DueAt`.
- Time is `TimeProvider`; the quota day is `QuotaDay.For(now)` (Pacific).
- Existing step pattern to copy: `EnrolmentEvaluator` (primary-constructor class over `ApplicationDbContext`, `IPublicChannelDataSource`, `IOptionsMonitor<FormatPredictorOptions>`, `TimeProvider`, `ILogger<T>`; a typed `RunAsync` plus explicit `ICollectorStep.RunAsync`; `db.ChangeTracker.Clear()` after each save and on failure; `PublicChannelErrorCodes.CodeOf(result)`; its private `IsStop` set: `QuotaRefused`, `QuotaExceeded`, `RateLimited`, `NotApproved`).

### Types from earlier sections (names are fixed; do not redefine)

- Entities (`PBA.Domain.Entities.FormatPredictor`, no navigation properties): `CohortVideo` (`Id`, `VideoId`, `CohortChannelId`, `FirstSeenAt`, `SettleBy`, `EarlySettleBy`, `Status`, `ConsecutiveMisses`, `LastMissAt`, `LastConfirmedAt`, `LastSeenAt`, `AbsentSince`, `LastConfirmCheckOn`, `VanishedAt`, `ReappearedAt`, `PublishTimeMismatch`, `LikelyShort`, `Source`); `CohortVideoMetadata` (`CohortVideoId`, `PublishedAt`, `DurationSeconds`, `RefreshedAt`, `Source`); `CohortVideoFlags` (`MadeForKids`, `CategoryId`, `RefreshedAt`, `Source`); `CohortVideoText` (`Title`, `RefreshedAt`, `Source`); `CohortVideoSnapshot` (`CapturedOn`, `Views`, `Likes`, `Comments`, `CapturedAt`, `Source`); `CohortVideoOutcome` (PK `CohortVideoId` + `Day`, `SettledAt`, `DueAt`, `Status`, `AgeHours`, `Level1..3`, `ReachedLevel1..3`, `EpochStartedOn`, `CrossedEpochChange`, `LikelyShort`, `Source`); `CohortChannelTracking` (PK `CohortChannelId`, `StartedAt`, `Source`, `UploadsChecksSucceeded`, `UploadsChecksFailed`, `LastSuccessfulCheckAt`, `LastUploadsCheckOn`, `WindowClosedAt`, `ConsecutiveMisses`, `LastMissAt`, `AbsentSince`, `LastChannelCheckOn`).
- DbSets: `CohortVideos`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`, `CohortVideoSnapshots`, `CohortVideoOutcomes`, `CohortChannelTracking`. Enums `VideoTrackingStatus { Tracking = 0, Finished = 1, Vanished = 2 }`, `ReadingStatus { OnTime = 0, Late = 1, Missing = 2 }`.
- `FormatPredictorOptions.Tracking.ToThresholds()` gives `TrackingThresholds(ObservationDays, UploadsGraceDays, EarlyReadingDay, ReadingDay, LateToleranceDays, LikelyShortMaxSeconds, VanishAfterMisses, MinHoursBetweenMisses, ExistenceRecheckDays, ViewCountEpochs, Levels)`.
- `DayReading.Deadline(publishedAt, day, lateToleranceDays)`; `DayReading.Resolve(publishedAt, IReadOnlyCollection<ViewReading> readings, day, lateToleranceDays, now)` returning `ReadingResult?` (`Status`, `Reading`, `AgeHours`); `ViewReading(CapturedAt, Views)`; `ViewLevels.Reached(views, levels)`; `ViewCountEpoch.Classify(publishedAt, day, epochs)` returning `EpochClassification(EpochStartedOn, CrossedEpochChange)`; `LikelyShortRule.IsLikelyShort(int? durationSeconds, int maxSeconds)`.
- Seam: `GetVideoStatsAsync(ids, ct)` returning `Result<IReadOnlyList<VideoStats>>` (`VideoId`, `PublishedAt`, `DurationSeconds`, `Views`, `Likes`, `Comments`); `GetVideoDetailsAsync(ids, ct)` returning `VideoDetails` (`VideoId`, `Title`, `MadeForKids`, `CategoryId`); `GetChannelsAsync`; `GetUploadsPageAsync(playlistId, token, ct)` returning `UploadsPage(Items, NextPageToken)` with `UploadItem(VideoId, VideoPublishedAt)`, newest first. At most 50 IDs per call. Callers key results by ID, never by order.
- Fixture: `FixturePublicChannelDataSource(world, clock, FixtureSourceBehaviour?)` with `AllOmittedBatch` (`EmptyList`/`NotFound`), `StatsWithheldVideoIds`, `DetailsWithheldVideoIds`, `FailingVideoIds`; `SyntheticVideo` traits `VanishedAt`, `ListedPublishSkew`, `GrowthTauDays`, `ViewsAt`, `IsPublicAt`; spec `UploadHorizonDays`. Doubles: `ScriptedPublicChannelDataSource` (`OnGetVideoStats`, `OnGetVideoDetails`, `VideoStatsCalls`, `VideoDetailsCalls`), `RecordingPublicChannelDataSource` (`StatsBatches`, `DetailsBatches`). Meter with `PerMinutePacer`.

---

## Plan gaps resolved in this section

1. **Publish basis without stored publish time.** The uploads-page time is Metadata and is never stored. `VideoSettler.PublishBasis(video, t)` = `SettleBy - (ReadingDay + LateToleranceDays)` days. It is used for `DueAt`, `Resolve` and `ViewCountEpoch.Classify` everywhere, so a vanished video whose metadata was deleted still settles correctly. Because `SettleBy` is recomputed from the stats publish time, the basis equals the stats time once one exists.
2. **Publish-time mismatch.** On the stats response that **creates** the metadata row, `VideoSettler.ApplyDeadlines` recomputes both deadlines from `VideoStats.PublishedAt` and returns how far `SettleBy` moved. If the shift exceeds one hour, `PublishTimeMismatch = true` and a warning is logged. Later responses re-apply deadlines from the metadata time without re-flagging.
3. **A stats return counts as "seen".** Every returned video gets `LastSeenAt = LastConfirmedAt = now` (equal to the snapshot's `CapturedAt`), `AbsentSince = null`, `ConsecutiveMisses = 0`; `LastMissAt` is kept (only a counted miss writes it). Metadata is upserted, `LikelyShort` set from the duration, and the snapshot added only if none exists for today.
4. **Stats eligibility.** `Status == Tracking`, `SettleBy > now`, channel `EnrolledAt != null && Status != Vanished`, same `Source`, and no snapshot with `CapturedOn == today` (checked before the call). Past `SettleBy` no reading can count, so the settle pass takes over.
5. **Confirm checks.** Candidates: `AbsentSince != null`, `Status != Vanished`, `LastConfirmCheckOn != today`, eligible channel, any of `Tracking`/`Finished` (sweep omissions included), oldest `AbsentSince` first. A returned video is treated as in gap 3 (no snapshot, no metadata) **and** its flags and text are upserted, since every column comes from that one call. An omitted video sets `LastConfirmCheckOn = today` and goes through `MissRule`. A failed call sets nothing, so the check is retried next run.
6. **One miss rule.** `MissRule.Counts(lastMissAt, now, minHours)` is true when `lastMissAt` is null, or when `QuotaDay.For(now) > QuotaDay.For(lastMissAt)` **and** `now - lastMissAt >= minHours` hours. A counted miss increments `ConsecutiveMisses` and sets `LastMissAt = now`; `ConsecutiveMisses >= VanishAfterMisses` vanishes. Videos and channels both use it.
7. **Video vanish save.** `Status = Vanished`, `VanishedAt = now`; no outcome, no raw row. It saves in the confirm batch's save (one video, one row; per-video fallback applies).
8. **Channel checks run twice.** Pending ones (tracking `AbsentSince != null`, `LastChannelCheckOn != today`) run before the uploads checks; those flagged by this run's uploads checks run after them, by the same query. A `NotFound` failure from `GetChannelsAsync` means all omitted, like the video methods.
9. **Not-found uploads check on a live channel.** When a channel check returns a channel whose `LastUploadsCheckOn == today` and whose pending marker was set, `TrackingStep` stages `UploadsChecksSucceeded++` and `LastSuccessfulCheckAt = now` before calling the rule, so the day counts as a successful check that found nothing. A marker from an earlier day (or from the sweep) is just cleared, never back-counted. A returned channel also gets `LastConfirmedAt = now` and its `CohortChannelMetadata` columns refreshed from the same `ChannelFacts` (keeps the uploads playlist ID alive).
10. **Uploads paging and window.** Eligible channels: `EnrolledAt != null`, `Status != Vanished`, `now < EnrolledAt + ObservationDays + UploadsGraceDays`, `LastUploadsCheckOn != today`. Pages newest first, stopping after the page whose oldest item predates `EnrolledAt`, or at `Enrolment.MaxUploadPages`. Registers only items with `EnrolledAt <= VideoPublishedAt < EnrolledAt + ObservationDays` and no existing `CohortVideo` with that `VideoId`. A listed video that is `Vanished` gets `ReappearedAt ??= now` and is not revived. A channel past its window gets `WindowClosedAt ??= now` (no API call).
11. **Coverage counting.** `LastUploadsCheckOn = today` on every attempted check. Counted failed: `Upstream`, thrown exceptions, `RateLimited`, `QuotaExceeded`, `QuotaRefused` (the last three also end Shared work). `NotApproved` ends Shared work and counts nothing. `NotFound` on a channel already confirmed present this quota day (`LastChannelCheckOn == today` and `AbsentSince == null`) counts at once as a successful check that found no videos, sets no marker and queues no channel check (review round 1, I-1: without this, the same-day channel-check rule skipped the post-uploads check every day and a channel with no public videos froze as never checked). Any other `NotFound` counts nothing and sets the tracking `AbsentSince ??= now`. A channel with no `CohortChannelMetadata` row is **skipped** with a warning and no count: there was no call, and keeping metadata fresh is the sweep's job (section 17 reports it).
12. **Tracking row timing.** `CohortChannelTracking` is created lazily on the first tracking contact (uploads check or channel check) with `StartedAt = now`, `Source = channel.Source`, by `ChannelVanishRule.GetOrAddTrackingAsync`.
13. **New video registration.** `Status = Tracking`, `FirstSeenAt = now`, deadlines from the listed time via `ApplyDeadlines`, `Source` from the channel. A video found after its deadlines is settled `Missing` for both days by this run's settle pass (plan N11).
14. **Settle pass uses the same method.** It calls `VideoSettler.SettleAsync` with the stored snapshots, for every video (any status, eligible or vanished channel with `EnrolledAt != null`) with a missing day row whose deadline has passed. `Resolve` returns the stored reading if one exists, else `Missing`, so the two write paths cannot disagree.
15. **Missing details.** Non-vanished videos of non-vanished enrolled channels with no flags row, oldest `FirstSeenAt` first. A return upserts flags and text and sets `LastSeenAt`/`LastConfirmedAt`; an omission does nothing (only stats omissions set `AbsentSince`).
16. **Split and stop.** `SplittingBatchCaller` retries a failed call once; a second failure splits the IDs in half and recurses, down to one ID, which is then recorded failed. A stop code ends that bucket's remaining calls; IDs not answered are failed (no miss). Exceptions other than cancellation count as `Upstream`.
17. **Save fallback.** One save per batch. If it throws: `ChangeTracker.Clear()`, then re-stage and save each video alone from the already-received call result (no new API call); a video whose own save fails is logged and skipped. The channel vanish is the one exception (gap 18).
18. **Channel vanish save.** `ChannelVanishRule` saves itself, once per channel: channel `Status = Vanished`; tracking `ConsecutiveMisses`, `LastMissAt`, `AbsentSince`, `LastChannelCheckOn`, `WindowClosedAt ??= now`; every video of the channel with `Status != Vanished` gets `Status = Vanished`, `VanishedAt = now`, `AbsentSince ??= tracking.AbsentSince`. On any exception the tracker is cleared and the outcome is `SaveFailed`: no miss counted, `LastChannelCheckOn` unset, so the next run retries.
19. **Status counts.** `StratumCountsDto.Enrolled` becomes `EnrolledAt != null`. `Vanished` becomes `Status == Vanished && EnrolledAt == null`, which keeps its slice 2 meaning (vanished candidates) and keeps the counts a partition. Enrolled channels that later vanished get their own field in section 17; the DTO shape does not change here.

---

## Tests first

All Infrastructure tests use `InMemoryContextFactory`, `TestClock` and `TestOptionsMonitor<FormatPredictorOptions>` unless marked Postgres. Fixture IDs only. Lifecycle tests set `DerivedMetricsApproved = true`, `ApprovalReference = "TEST-APPROVAL"`.

### 0. Harness: `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingTestHarness.cs` (new)

`internal sealed class TrackingTestHarness`, modelled on `EnrolmentTestHarness`:
- `Start = 2026-12-01 19:00 UTC` (11:00 Pacific, no DST change for 60 days; the time-of-day offset in every reading test is pinned from it).
- `Factory`, `Clock`, `Options` (approved, default `Tracking` block), `Configure(tracking?, quota?)`.
- `EnrolledChannel(SyntheticWorld world, string channelId, DateTimeOffset enrolledAt)`: seeds `CohortChannel` (`Status = Enrolled`, `EnrolledAt`) plus `CohortChannelMetadata` with the world's playlist ID.
- `Fixture(world, behaviour?)`, `Metered(inner)` (real `QuotaGuard` and `PerMinutePacer` with the recording delay from section 13).
- `RunAsync(source, context?)` builds `TrackingStep` with a fresh context, `VideoSettler`, `ChannelVanishRule`; returns `TrackingRunResult`.
- `PassDaily(source factory, days, skip?)`: advance 24 h per pass, skipping listed days.
- `All<T>()`, `Video(videoId)`, `Outcome(videoId, day)`, `Tracking(channelId)`.

### 1. `MissRuleTests.cs` (new)
- `Counts_NoPreviousMiss_True`.
- `Counts_SameQuotaDay_False` (two misses 6 h apart, same Pacific day).
- `Counts_NextQuotaDayUnderMinHours_False` (23:30 and 00:30 Pacific).
- `Counts_NextQuotaDayAtMinHours_True` (exactly 20 h, next day).
- `Counts_MinHoursOption_Respected` (min 30: 24 h false).

### 2. `TrackingPlannerTests.cs` (new, pure)
- `OrderStats_UrgentByOpenDeadline_ThenOthersOldestFirst`: a day-7-due, a day-14-due with an earlier deadline, two not yet due; expected order pinned.
- `OrderStats_Day7RowPresent_UsesSettleBy`.
- `OrderStats_Ties_VideoIdOrdinal`.
- `OrderUploadsChecks_NeverSucceededFirst_ThenOldestSuccess_ThenChannelId`.
- `OrderDetails_OldestFirstSeenFirst`.

### 3. `VideoSettlerTests.cs` (new)
- `Settle_ReadingAddedButUnsaved_DatabaseQueryMisses_ReadingListHits`: stage a snapshot without saving; assert a `CohortVideoSnapshots` query returns none, then `SettleAsync` with the list writes the day-7 row `OnTime`; one `SaveChanges` persists both.
- `Settle_RowExistsInDatabase_WritesNothing` and `Settle_RowAddedUnsaved_WritesNothing` (second call in the same context).
- `Settle_LateReading_StoresRealAge` (14 d + 26 h: `Late`, `AgeHours == 362`).
- `Settle_DeadlinePassedNoReading_MissingWithNullFlags_DueAtFromBasis`: no metadata row; `DueAt == SettleBy - 2 days` for day 14, `EarlySettleBy - 2 days` for day 7; `AgeHours` and all `ReachedLevelN` null.
- `Settle_LevelsCopiedFromThresholds_FlagsFromViews` (views 12,000: true, true, false; levels 1,000/10,000/100,000 stored).
- `Settle_EpochAndLikelyShortStored` (publish basis before 2026-11-16 boundary, day 14 crossing it: `CrossedEpochChange`; `LikelyShort` copied from the key row, null stays null).
- `Settle_Day14Row_SetsFinished_OnlyFromTracking` (a `Vanished` video stays `Vanished`).
- `ApplyDeadlines_RecomputesBoth_ReturnsShift`.

### 4. `VideoSettlerPostgresTests.cs` (new, Postgres, `ChannelAnalyticsDbFixture`)
- `Settle_OnTimeLateMissing_AllSatisfyCheckConstraint`: saves without `CK_CohortVideoOutcomes_MissingHasNoReading` violations.
- `Settle_TwoContextsSameDay_OneRow` (the PK holds; the second run writes nothing).

### 5. `ChannelVanishRuleTests.cs` (new)
- `Apply_Returned_ClearsMarkerAndMisses_SetsCheckDay`.
- `Apply_FirstOmission_CountsMiss_SetsAbsentSince`.
- `Apply_SecondOmissionSameDay_NotCounted`.
- `Apply_SecondCountedOmission_ChannelAndVideosVanishedInOneSave`: three videos (one already `Vanished` with its own `AbsentSince`); all non-vanished get `VanishedAt == now` and the channel's `AbsentSince`; the already-vanished one is unchanged; `WindowClosedAt` set; **no** `CohortVideoOutcome` written.
- `Apply_VanishSaveFails_NothingApplied_NoMissCounted` (`SaveChangesInterceptor` throws on a change set containing the channel): fresh context shows channel `Enrolled`, misses 1, every video `Tracking`.
- `GetOrAddTracking_CreatesOnce_StartedAtNow`.

### 6. `TrackingStepStatsTests.cs` (new)
- `Stats_SnapshotSave_SetsLastConfirmedAtEqualToCapturedAt` (section 15 contract).
- `Stats_SecondPassSameQuotaDay_NoCallNoSnapshot` (recorded `StatsBatches` empty on pass 2).
- `Tracking_SettlingReadingAndDayRowInOneSave_OnTime` (interceptor counts one save holding both).
- `Stats_FirstResponse_RecomputesSettleBy_FlagsMismatchOverOneHour` (`ListedPublishSkew = -1 day`: `SettleBy` moves 24 h, flag true; skew 30 min: false).
- `Stats_Omitted_SetsAbsentSince_NoSnapshot_NoMiss`.
- `Stats_NotFoundOrEmpty_AllOmitted_BothModes` (theory over `AllOmittedBatchMode`).
- `Stats_ReturnedAfterOmission_ClearsAbsentSinceAndMisses`.
- `Stats_LikelyShortFromDuration`.
- `Stats_Batches50_KeyedById` (scripted source returns reversed order; every row matched by ID).
- `Tracking_BatchStatsStarved_UrgentReadingsDoneFirst`: 60 tracked videos, `BatchGetStatsDailyCalls = 1` through the real meter; the one call carries the 50 most urgent per `TrackingPlanner`; Shared work and the settle pass still ran.

### 7. `TrackingStepSharedTests.cs` (new)
- `Confirm_RunsBeforeUploadsAndDetails` (recorded call order: details for confirm, channels, uploads, details).
- `Tracking_PartialBatch_MissRules`, one test per bullet of plan 3.5: confirmed omission is one miss; `DetailsWithheld`-only omission is no miss and sets `LastSeenAt`/`LastConfirmedAt`; same-day second miss ignored; under 20 h ignored; second counted miss vanishes; 11 vanished videos in a 12-ID batch all record misses; empty and `NotFound` both count as all omitted (both modes).
- `Confirm_FailedCall_NoMiss_CheckRetriedNextRun`.
- `Tracking_SharedStarvedAfterOmission_ConfirmRunsFirstNextRun_FactsCorrect`: Shared ceiling 0 on the omission day; next run's first Shared call is the confirm check; after two days the video is `Vanished` with `AbsentSince` from the first omission.
- `Tracking_DeletionConfirmedAfterDay14Row_FactsStillShowDeletedBefore14`: vanish at 13.5 d, Shared starved until after day 16; day-14 row `Missing`; then vanish confirmed; `AbsentSince <= DueAt` holds.
- `Tracking_VanishedVideoSeenAgain_RecordsReappearance_NotRevived` (video in both withheld sets, listed on uploads).
- `Tracking_UploadsNotFound_NoCoverageFailure_ChannelCheckQueued` (scripted uploads `NotFound`; channel returned: succeeded +1, failed 0, marker cleared).
- `Tracking_UploadsNotFound_ChannelOmittedTwice_ChannelAndVideosVanishedInOneSave` (two daily passes).
- `Tracking_ChannelVanishSaveFails_NothingApplied_RetriedNextRun`.
- `Uploads_RegistersOnlyInWindowVideos` (before `EnrolledAt`, at `EnrolledAt`, at `+60 d` excluded).
- `Uploads_FoundAfterDeadlines_SettledMissingSameRun`.
- `Uploads_WindowEnds_ClosedNoMoreChecks` (day 62 checked, day 63 not; `WindowClosedAt` set).
- `Uploads_NoChannelMetadata_SkippedNotCounted`.
- `Details_MissingFlags_FetchedForNonVanishedOnly` (vanished video and vanished channel's video not requested).

### 8. `TrackingStepFailureTests.cs` (new; plan 3.3, offset pinned at 3 h past publish time of day)
- `Tracking_OneMissedDay_SettlesLate_OthersUnaffected` (reading at 15 d 3 h: `Late`, `AgeHours == 363`).
- `Tracking_TwoMissedDays_SettlesMissing_Counted` (due on first missed day: `Missing`; due on second: `Late`).
- `Tracking_FailedChannel_CoverageCountsIt_OthersWritten_CaughtUpNextDay`.
- `Tracking_SaveFailsForOneVideo_OnlyThatVideoSkipped`.
- `Tracking_CallFailsRepeatedly_BatchSplit_BadIdIsolated` (`FailingVideoIds` = the most urgent of 8, so it sits in the first half each time; recorded batch sizes, in order, 8, 8, 4, 4, 2, 2, 1, 1, 1, 2, 4; the bad ID gets no snapshot and no `AbsentSince`; the other 7 have snapshots).
- `Tracking_QuotaStop_StopsOnlyThatBucket_NothingHalfWritten`.
- `Tracking_RestartBetweenPasses_NoDayRowLostOrDuplicated` (new context, same clock; then a pass a day later).
- `Tracking_DayRowWrittenWithItsReading_RetentionAfterVanishLosesNothing` (Postgres variant optional; run `RetentionSweeper` between passes: day-7 row keeps its flags).
- `Tracking_FullWindowApproved_EveryVideoSettlesBothDays` (76 daily passes over a world with `UploadHorizonDays = 60`).

### 9. Slice 2 tests (modify)
- `EnrolmentEvaluatorTests`: add `Enrolment_VanishedEnrolledChannel_FreesNoSlot` (target 2, two enrolled, one then set `Vanished`; a third enrollable candidate is rejected `StratumFull`).
- `DiscoveryStepTests`: add `Discovery_VanishedEnrolledChannel_StillFillsStratum` (stratum at target with one vanished enrolled channel gets no searches).
- `GetFormatPredictorStatusHandlerTests`: add `Handle_EnrolledThenVanished_CountsEnrolledNotVanished`.
- `CollectorDependencyTests`: expected set gains `TrackingStep`; step count 2 to 3.

---

## Implementation

All new Infrastructure files are in `src/PBA.Infrastructure/Services/FormatPredictor/`, namespace `PBA.Infrastructure.Services.FormatPredictor`.

### 1. `MissRule.cs`
`public static class MissRule`: `public static bool Counts(DateTimeOffset? lastMissAt, DateTimeOffset now, int minHoursBetweenMisses)` (gap 6) and `public static bool Vanishes(int consecutiveMisses, int vanishAfterMisses) => consecutiveMisses >= vanishAfterMisses`.

### 2. `TrackingPlanner.cs`
`public static class TrackingPlanner` plus three records (own files: `StatsCandidate.cs`, `UploadsCandidate.cs`, `DetailsCandidate.cs`):
- `StatsCandidate(Guid Id, string VideoId, DateTimeOffset EarlySettleBy, DateTimeOffset SettleBy, bool HasEarlyRow)`.
- `UploadsCandidate(Guid CohortChannelId, string ChannelId, DateTimeOffset? LastSuccessfulCheckAt)`.
- `DetailsCandidate(Guid Id, string VideoId, DateTimeOffset FirstSeenAt)`.
- `OrderStats(IReadOnlyList<StatsCandidate>, int lateToleranceDays, DateTimeOffset now)`: open deadline = `HasEarlyRow ? SettleBy : EarlySettleBy`; urgent when `now >= openDeadline - lateToleranceDays` days; urgent first by open deadline, then the rest by `SettleBy` (oldest publish first), ties by `VideoId` ordinal.
- `OrderUploadsChecks(...)`: null `LastSuccessfulCheckAt` first, then ascending, then `ChannelId` ordinal.
- `OrderDetails(...)`: `FirstSeenAt`, then `VideoId` ordinal.

### 3. `SplittingBatchCaller.cs` and `VideoBatchOutcome.cs`
- `public sealed record VideoBatchOutcome<T>(IReadOnlyDictionary<string, T> Returned, IReadOnlyList<string> Omitted, IReadOnlyList<string> Failed, string? StopCode)`.
- `internal static class SplittingBatchCaller`: `Task<VideoBatchOutcome<T>> CallAsync<T>(IReadOnlyList<string> ids, Func<IReadOnlyList<string>, CancellationToken, Task<Result<IReadOnlyList<T>>>> call, Func<T, string> idOf, ILogger logger, CancellationToken ct)` per gap 16; `NotFound` puts every ID in `Omitted`. `internal static bool IsStop(string? code)` with the evaluator's four codes.

### 4. `VideoSettler.cs`
`public sealed class VideoSettler(ApplicationDbContext db)`:
- `public async Task<int> SettleAsync(CohortVideo video, IReadOnlyCollection<ViewReading> readings, TrackingThresholds t, DateTimeOffset now, CancellationToken ct)`: for `t.EarlyReadingDay` then `t.ReadingDay`: skip when `db.CohortVideoOutcomes.FindAsync([video.Id, day], ct)` finds a row (FindAsync sees tracked `Added` rows and the database); else `DayReading.Resolve(PublishBasis(video, t), readings, day, t.LateToleranceDays, now)`; on a result, add the row (`SettledAt = now`, `DueAt = basis + day`, levels from `t.Levels[0..2]`, flags from `ViewLevels.Reached` or null when `Missing`, epoch from `ViewCountEpoch.Classify(basis, day, t.ViewCountEpochs)`, `LikelyShort = video.LikelyShort`, `Source = video.Source`). If the day-14 row now exists and `Status == Tracking`, set `Finished`. Returns rows added.
- `public static DateTimeOffset PublishBasis(CohortVideo video, TrackingThresholds t)` (gap 1).
- `public static TimeSpan ApplyDeadlines(CohortVideo video, DateTimeOffset publishedAt, TrackingThresholds t)`: sets `SettleBy` (`ReadingDay`) and `EarlySettleBy` (`EarlyReadingDay`) with `DayReading.Deadline`; returns the absolute `SettleBy` shift.

### 5. `ChannelVanishRule.cs`, `ChannelObservation.cs`, `ChannelCheckOutcome.cs`
- `public enum ChannelObservation { Returned = 0, Omitted = 1 }` (a failed call is never passed in).
- `public enum ChannelCheckOutcome { Seen = 0, MissNotCounted = 1, MissCounted = 2, Vanished = 3, SaveFailed = 4 }`.
- `public sealed class ChannelVanishRule(ApplicationDbContext db, ILogger<ChannelVanishRule> logger)`. No data source (keeps `CollectorDependencyTests` true: only steps take the seam).
- `public async Task<ChannelCheckOutcome> ApplyAsync(Guid cohortChannelId, ChannelObservation observation, TrackingThresholds t, DateTimeOffset now, CancellationToken ct)`: loads the channel and `GetOrAddTrackingAsync`; sets `LastChannelCheckOn = QuotaDay.For(now)`; `Returned` clears `AbsentSince` and `ConsecutiveMisses`; `Omitted` sets `AbsentSince ??= now`, applies `MissRule`, and on vanish applies gap 18. Saves once, including whatever the caller staged for this channel, then clears the tracker; on exception clears and returns `SaveFailed`.
- `public async Task<CohortChannelTracking> GetOrAddTrackingAsync(CohortChannel channel, DateTimeOffset now, CancellationToken ct)` (gap 12).

### 6. `TrackingRunResult.cs`
`public sealed record TrackingRunResult(int Readings, int Omitted, int ConfirmChecks, int MissesCounted, int VideosVanished, int ChannelsVanished, int UploadsChecksSucceeded, int UploadsChecksFailed, int VideosRegistered, int DetailsWritten, int OutcomesWritten, string? StatsStopCode, string? SharedStopCode)`.

### 7. `TrackingStep` (partial class, five files)
`public sealed partial class TrackingStep(ApplicationDbContext db, IPublicChannelDataSource dataSource, VideoSettler settler, ChannelVanishRule vanishRule, IOptionsMonitor<FormatPredictorOptions> options, TimeProvider timeProvider, ILogger<TrackingStep> logger) : ICollectorStep`. `Name => "Tracking"`. `public const int VideosPerCall = 50;`

- **`TrackingStep.cs`**: `public async Task<TrackingRunResult> RunAsync(CancellationToken ct)` plus explicit `ICollectorStep.RunAsync`. Builds a private `RunState` (now, today, thresholds via `options.CurrentValue.Tracking.ToThresholds()`, source, counters). Calls `ReadStatsAsync`; then, unless Shared stopped, `ConfirmAsync`, `CheckChannelsAsync`, `CheckUploadsAsync`, `CheckChannelsAsync` again, `FetchDetailsAsync`, each skipped once a Shared stop is recorded; then `SettleDueAsync` always. Logs one summary line. Eligible-channel predicate in one private query helper: `EnrolledAt != null && Status != CohortStatus.Vanished && Source == source`.
- **`TrackingStep.Stats.cs`**: load candidates (gap 4), `TrackingPlanner.OrderStats`, chunk 50, `SplittingBatchCaller.CallAsync(dataSource.GetVideoStatsAsync)`. Per batch: `StageStatsAsync(videoIds, outcome)` loads tracked videos, metadata and stored snapshots for the batch, applies gap 3 to returned IDs (with gap 2 on metadata creation, through the `VideoRowWriter.ApplyStats` it shares with the sweep) and calls `settler.SettleAsync` with stored plus new readings, sets `AbsentSince ??= now` on omitted IDs; save per gap 17. A stop ends stats work only.
- **`TrackingStep.Confirm.cs`**: gap 5 and gap 7 through `GetVideoDetailsAsync`.
- **`TrackingStep.Channels.cs`** (split out after review round 1 to keep Uploads under 400 lines): `CheckChannelsAsync` (gap 8 and 9, then `vanishRule.ApplyAsync` per channel; one `GetChannelsAsync` per 50 channels; a failed refresh staging is logged, cleared and skipped).
- **`TrackingStep.Uploads.cs`**: `CheckUploadsAsync` (gaps 10, 11, 13; one save per channel; on save failure clear, then save a failed-check count alone), `FetchDetailsAsync` (gap 15).
- **`TrackingStep.Settle.cs`**: `SettleDueAsync` loads videos with `EarlySettleBy <= now` and no day-7 row, or `SettleBy <= now` and no day-14 row, of channels with `EnrolledAt != null`; stored snapshots as readings; 50 per save with per-video fallback.

Every method under 50 lines; each file under 400.

### 8. Slice 2 changes
- `EnrolmentEvaluator.cs` line 37 and `DiscoveryStep.cs` line 74: `c.Status == CohortStatus.Enrolled` becomes `c.EnrolledAt != null`, with the comment "Was enrolled: a later vanish must not free the slot (selection by outcome)."
- `GetFormatPredictorStatus.cs`: `ChannelRow` gains `DateTimeOffset? EnrolledAt`; `Enrolled` counts `EnrolledAt != null`; `Vanished` counts `Status == Vanished && EnrolledAt == null` (gap 19).

### 9. DI: `src/PBA.Infrastructure/DependencyInjection.FormatPredictor.cs`
Add `services.AddScoped<VideoSettler>();` and `services.AddScoped<ChannelVanishRule>();`, and `services.AddScoped<ICollectorStep, TrackingStep>();` **after** the `DiscoveryStep` line and **before** the `EnrolmentEvaluator` lines. Section 17 inserts `ExistenceSweepStep` after it and pins the order.

---

## Files

| Action | Path |
| --- | --- |
| New | `src/PBA.Infrastructure/Services/FormatPredictor/MissRule.cs` |
| New | `.../TrackingPlanner.cs`, `StatsCandidate.cs`, `UploadsCandidate.cs`, `DetailsCandidate.cs` |
| New | `.../SplittingBatchCaller.cs`, `VideoBatchOutcome.cs` |
| New | `.../VideoSettler.cs` |
| New | `.../ChannelVanishRule.cs`, `ChannelObservation.cs`, `ChannelCheckOutcome.cs` |
| New | `.../TrackingRunResult.cs` |
| New | `.../TrackingStep.cs`, `TrackingStep.Stats.cs`, `TrackingStep.Confirm.cs`, `TrackingStep.Uploads.cs`, `TrackingStep.Settle.cs` |
| Modify | `src/PBA.Infrastructure/Services/FormatPredictor/EnrolmentEvaluator.cs`, `DiscoveryStep.cs` |
| Modify | `src/PBA.Application/Features/FormatPredictor/Queries/GetFormatPredictorStatus.cs` |
| Modify | `src/PBA.Infrastructure/DependencyInjection.FormatPredictor.cs` |
| New | `tests/PBA.Infrastructure.Tests/FormatPredictor/TrackingTestHarness.cs`, `MissRuleTests.cs`, `TrackingPlannerTests.cs`, `VideoSettlerTests.cs`, `VideoSettlerPostgresTests.cs`, `ChannelVanishRuleTests.cs`, `TrackingStepStatsTests.cs`, `TrackingStepSharedTests.cs`, `TrackingStepFailureTests.cs` |
| Modify | `tests/PBA.Infrastructure.Tests/FormatPredictor/EnrolmentEvaluatorTests.cs`, `DiscoveryStepTests.cs`, `CollectorDependencyTests.cs`; `tests/PBA.Application.Tests/FormatPredictor/GetFormatPredictorStatusHandlerTests.cs` |

---

## Done when

- Every test above passes; `dotnet build` has no warnings; `dotnet test PBA.slnx` is green, including all slice 1 and 2 tests unchanged apart from section 9's edits.
- A snapshot save always leaves `LastConfirmedAt == CapturedAt` and `LastSeenAt` set; a vanish always sets `Status = Vanished`.
- No path writes an outcome row twice, writes one for a vanish, or writes a raw row for a `Vanished` video.
- A channel vanish is all-or-nothing, proven by the failing-save test.
- The 3.3 failure-isolation tests pass with the time-of-day offset pinned.
- `CollectorDependencyTests` expects three steps, with `TrackingStep` between discovery and enrolment.
