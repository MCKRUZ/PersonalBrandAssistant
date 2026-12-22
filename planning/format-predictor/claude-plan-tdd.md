# Format Predictor: test plan (TDD companion to claude-plan.md)

This file mirrors `claude-plan.md` section by section. Each stub says what the test sets up, what it does, and what it asserts. Write each test first, watch it fail, then build the code that makes it pass.

**Conventions** (from `claude-research.md` §2–§3):

- xUnit 2.9.3, Moq, names in `Method_Scenario_Result` form.
- Pure logic: plain unit tests in `tests/PBA.Application.Tests/FormatPredictor/`.
- Services over EF: `tests/PBA.Infrastructure.Tests/FormatPredictor/`. Use EF InMemory where `ExecuteDeleteAsync`, check constraints and migrations aren't involved. Use Testcontainers Postgres (`pgvector/pgvector:pg16`, the `ChannelAnalyticsDbFixture` pattern with `MigrateAsync`) where they are.
- Time is always a settable `TimeProvider` (the `FixedClock` pattern from `tests/PBA.Infrastructure.Tests/Publishing/FixedClock.cs`, extended with `Advance`). No test reads the wall clock.
- Hosted services are driven through their `internal` pass method (the poller's `PollAllAsync` shape), with a mocked `IServiceScopeFactory` harness.
- No test makes a network call. The only data source in any test is `FixturePublicChannelDataSource` over `SyntheticWorld`, or a hand-written fake.

---

## Slice 1: storage, gates, quota guard, retention

### 1.1 Data classes, and why every row has exactly one clock

Covered by the retention and coverage tests in 1.8. No separate stubs: the classes are only meaningful through what the sweeper deletes.

### 1.2 Entities

No behaviour of their own. Covered by:

- # Test: `EveryFormatPredictorEntity_HasRetentionRule_WithNonNullableTimestamp`. Walk the built EF model; for every entity type in the `PBA.Domain.Entities.FormatPredictor` namespace, assert `RetentionRegistry` has an entry, and that the entry's timestamp property exists on the entity and is not nullable. No `Source` filter. A new entity added without a rule fails here.

### 1.3 Persistence

All on Testcontainers Postgres, migrated with the real migration.

- # Test: `Migration_AppliesAndRollsBack`. Migrate up to `AddFormatPredictor`, assert the nine tables exist; migrate down to the previous migration, assert they are gone and the earlier tables are intact.
- # Test: `CheckConstraint_FixtureSourceWithRealLookingId_Rejected`. Insert a `CohortChannel` with `Source = Fixture` and `ChannelId = "UCabc..."`: the save throws a Postgres check violation. The same row with `FIXTURE_abc` saves. Repeat for `DiscoveryHit`.
- # Test: `UniqueIndex_SnapshotPerChannelPerDay_RejectsDuplicate`. Two snapshots for one channel on one `CapturedOn`: second save throws.
- # Test: `DeleteChannel_CascadesToMetadataSnapshotsDecisions`. Delete a `CohortChannel`; its children are gone, other channels' rows remain.
- # Test: `DeleteFormatDefinition_WithCohortChannels_Restricted`. Deleting a format that a channel's stratum points at throws; nothing is deleted.
- # Test: `JsonbColumns_RoundTrip`. `SearchQueries`, `Reasons`, `DeletedByTable` and `FailedTables` read back equal to what was written.

### 1.4 Configuration

`tests/PBA.Infrastructure.Tests/FormatPredictor/OptionsValidationTests.cs`. Each failing case starts from valid defaults and changes one value, so the failure is attributable.

- # Test: `Validate_Defaults_Succeed`.
- # Test: `Validate_LimitPlusMarginOver30_Fails`. Metadata, text and unapproved clocks each tried at a value that crosses 30 with the margin; each fails with a message naming the setting.
- # Test: `Validate_ApprovedMonthsOver36_Fails`.
- # Test: `Validate_MarginUnder1Day_Fails`.
- # Test: `Validate_CeilingAboveGoogleLimit_Fails`. One case per bucket.
- # Test: `Validate_ApprovedWithoutReference_Fails`. Approved with null, empty and whitespace references.
- # Test: `Validate_YouTubeApiSourceBeforeSlice6_Fails`.
- # Test: `Validate_EnabledFixtureInProduction_Fails`. Same options pass in Development.
- # Test: `Validate_PacificZoneUnresolvable_Fails`. The validator takes a zone resolver; a resolver that throws makes validation fail.
- # Test: `Defaults_BothGatesOff`. Reads the real `src/PBA.Api/appsettings.json` (as `CutoverTests` does): `Enabled` and `DerivedMetricsApproved` are false, `Source` is `Fixture`.
- # Test: `Startup_InvalidOptions_HostFailsToStart`. Build a host with `AddFormatPredictorDependencies` and a bad value; `StartAsync` throws `OptionsValidationException`.

### 1.5 The public-data seam, the gate and the quota meter

**Gate and composition**

- # Test: `Gate_NotApproved_EveryInterfaceMethodMakesZeroInnerCalls`. Reflect over every method of `IPublicChannelDataSource`, invoke each through the gate with default arguments; every result is a `NotApproved` error and the strict inner mock records zero calls. This is the class-level test: a method added later is covered automatically.
- # Test: `Gate_EnabledFalse_ZeroInnerCalls`.
- # Test: `Gate_ApprovedWithoutReference_ZeroInnerCalls`.
- # Test: `Gate_AllConditionsMet_PassesThrough`. Inner result is returned unchanged.
- # Test: `Composition_FixtureSource_ResolvesMeteredFixture`. Build the real container from `AddFormatPredictorDependencies`; the resolved `IPublicChannelDataSource` is a `MeteredPublicChannelDataSource` whose inner is the fixture source.
- # Test: `Composition_NoUnwrappedLiveSourceRegistered`. Scan the service collection: exactly one `IPublicChannelDataSource` descriptor, and it uses the factory.
- # Test: `Architecture_FormatPredictorNeverReferencesOAuthClientOrGoogleSdk`. For every type in the FormatPredictor namespaces, inspect fields, constructor parameters, properties and method signatures: none is `IYouTubeApiClient` or from a `Google.Apis` assembly.

**Quota guard** (InMemory database shared by name; the ledger is asserted through a separate context)

- # Test: `Reserve_CommitsLedgerRowBeforeInnerCall`. The fake inner source, during its call, opens its own context and finds the `Reserved` row.
- # Test: `Reserve_UsedPlusCostEqualsCeiling_Allowed`.
- # Test: `Reserve_UsedPlusCostExceedsCeiling_RefusedAndNothingWritten`. Result is `QuotaRefused`; ledger row count unchanged; inner not called.
- # Test: `ReservedAndFailedRows_CountTowardCeiling`. Seed `Reserved` and `Failed` rows; they consume the ceiling.
- # Test: `SuccessfulCall_RowMarkedSucceeded`; `UpstreamError_RowMarkedFailed`.
- # Test: `QuotaExceeded_ClosesOnlyThatBucket_ForRestOfDay`. Inner returns quota-exceeded on search; later searches refused with `QuotaExceeded` without calling inner; a `Shared` call still goes through.
- # Test: `ClosedBucket_SurvivesRestart`. New guard instance over the same database still refuses.
- # Test: `RateLimited_DoesNotCloseBucket`. Inner returns rate-limited; the call returns `RateLimited`; the next call reaches inner.
- # Test: `ClosedBucket_ReopensAtPacificMidnight_SummerAndWinter`. Close a bucket at 23:59 Pacific in July (UTC-7) and January (UTC-8); one minute later the bucket is open and the spend is zero.
- # Test: `QuotaDay_LosAngelesZoneResolves`. `QuotaDay.For(instant)` returns the Pacific calendar date for instants on either side of both offsets.
- # Test: `FixtureSpend_DoesNotCountAgainstLiveBudget`. Fill the ceiling with `Fixture` rows; a `YouTubeApi` reservation is allowed.
- # Test: `CallerFailure_DoesNotLoseLedgerRows`. The caller's scoped context throws on `SaveChanges` and is cleared; the ledger rows, read through a fresh context, remain.
- # Test: `ConcurrentReservations_NeverExceedCeiling`. Many parallel reservations against a ceiling of N: exactly N succeed.

**Retention health**

- # Test: `RetentionHealth_NoRunYet_Unhealthy`.
- # Test: `RetentionHealth_StaleOrFailedLastRun_CollectorRefuses`. Last completed run 26 hours and 1 minute old: unhealthy. Last run with a failed table: unhealthy. Fresh clean run: healthy. Incomplete run (no `CompletedAt`) is ignored.

**Fixture source**

- # Test: `SyntheticWorld_SameSeed_SameChannels`. Two worlds with one seed produce identical channels and uploads.
- # Test: `SyntheticWorld_AllIdsCarryFixturePrefix`.
- # Test: `FixtureSource_SearchHonoursPublishedAfterAndDateOrder`. Hits are newest first and none is before `PublishedAfter`.
- # Test: `FixtureSource_GetChannels_MoreThan50Ids_Fails`.
- # Test: `FixtureSource_VanishedChannel_OmittedFromGetChannels`.
- # Test: `FixtureSource_UploadsPages_NewestFirst_EndWithNullToken`.

### 1.6 Retention job

**Policy** (pure; `tests/PBA.Application.Tests/FormatPredictor/RetentionPolicyTests.cs`)

- # Test: `CutoffFor_EachClass_AppliesLimitMinusMargin`. Theory over each class and approval state.
- # Test: `CutoffFor_StatisticsUnapproved_Is30DaysMinusMargin`.
- # Test: `CutoffFor_StatisticsApproved_IsConfiguredMonths`.
- # Test: `CutoffFor_DerivedUnapproved_Is30DaysMinusMargin`.
- # Test: `CutoffFor_MetadataApproved_Still30DaysMinusMargin`. Approval never lengthens the metadata clock.
- # Test: `CutoffFor_OwnWithNoLimit_ReturnsNull`.

**Sweeper** (Testcontainers Postgres; rows seeded at exact ages relative to the test clock)

- # Test: `Sweep_StatisticsUnapproved_DeletedAtLimitMinusMargin_KeptJustBefore`. One snapshot one minute past the cutoff is deleted; one a minute before it survives.
- # Test: `Sweep_StatisticsApproved_KeptPast30Days_WhileParentConfirmed`.
- # Test: `Sweep_StatisticsApproved_DeletedWhenParentUnconfirmedFor30Days`.
- # Test: `Sweep_VanishedParent_ChannelSnapshotsDeleted_KeyRowAndDecisionsKept`.
- # Test: `Sweep_MetadataNotRefreshed_Deleted_StatisticsSurvive`. Proves the clocks are decoupled.
- # Test: `Sweep_DerivedPastCutoff_KeyRowDeleted_ChildrenCascade`.
- # Test: `Sweep_OwnTables_LedgerAndRunsOlderThan400Days_Deleted_FormatsKept`.
- # Test: `Sweep_FixtureRows_FollowSameClocks`.
- # Test: `Sweep_UnknownSource_TreatedAsLive`.
- # Test: `Sweep_OneTableFails_OthersSwept_FailedTablesRecorded`. A `DbCommandInterceptor` throws on one table's `DELETE`; other tables are swept, `FailedTables` names the failed one, and `CompletedAt` is set.
- # Test: `Sweep_RecordsDeletedCountsPerTable`.
- # Test: `Sweep_ApprovalDropped_SkipsApprovalDependentDeletes_UntilRevocationConfirmed`. Previous run approved; config now unapproved: approved-age statistics and derived rows survive; metadata past cutoff and vanished-parent statistics are still deleted; the run records `ApprovalDependentDeletesSkipped`.
- # Test: `Sweep_ApprovalRevocationConfirmed_DeletesNormally`.

**Hosted service**

- # Test: `RetentionService_RunsAtStartup_AndWhenFeatureDisabled`. With `Enabled = false`, the first pass runs before any delay and writes a completed `RetentionRun`.
- # Test: `RetentionService_AfterDowntime_FirstRunCatchesUp`. Seed rows, advance the clock three days, run one pass: everything past its cutoff is gone in that one pass.
- # Test: `RetentionService_SweeperThrows_LoopContinues`. One pass fails outright; the next pass still runs.

### 1.7 Files (slice 1)

No tests of its own.

### 1.8 Tests (slice 1)

The stubs above are the full slice 1 list. Docker must be running for the Postgres tests; like the existing persistence tests, they fail rather than skip without it.

---

## Slice 2: discovery and enrolment, on fixtures

### 2.1 Format list

- # Test: `SeedFile_AtLeast40Formats_AllRatingsProposed`. Parse the real JSON: at least 40 entries, unique keys, 1 to 3 queries each, ratings 1..5, every `RatingStatus` is `Proposed`.
- # Test: `SeedFile_IncludesDullFormats`. At least one entry is flagged or named as a deliberately plain format, so the study can show plain beats exciting.
- # Test: `Seed_AddsMissing_NeverOverwritesOwnerEdits`. Seed once; edit one format's ratings and status; seed again: the edit stands and a newly added key appears.

### 2.2 One collector service

- # Test: `Collector_Disabled_MakesNoCalls`. Strict fake source records zero calls.
- # Test: `Collector_RetentionUnhealthy_MakesNoCalls`.
- # Test: `Collector_Enabled_RunsDiscoveryThenEnrolment`. Order observed on the fake source.
- # Test: `Collector_IsOnlyHostedServiceDependingOnDataSource`. Scan registered hosted services: only the collector takes `IPublicChannelDataSource`.

### 2.3 Discovery

- # Test: `Discovery_EveryHitRecordedWithQueryRankTime`. One run row per call; each hit row has rank 1..n in returned order and the run time.
- # Test: `Discovery_AlwaysDateOrder`. Every request reaching the source is date ordered with `PublishedAfter` = now minus the window.
- # Test: `Discovery_NewChannelBecomesCandidate_StratumIsFirstFindingFormat`. The same channel found later by another format keeps its first stratum.
- # Test: `Planner_EmptiestStrataFirst`. With fewer searches than formats, the formats with the fewest enrolled channels get them.
- # Test: `Planner_FullStrataGetNoSearches`.
- # Test: `Planner_NeverExceedsDailySearchCeiling`.

### 2.4 Enrolment

**View blindness**

- # Test: `Enrolment_TwoWorldsDifferingOnlyInViews_ProduceIdenticalDecisions`. Two worlds, one seed; world B's per-video views scaled by seeded random factors from 0 to 1,000, some zeroed; seed written to test output. Assert identical enrolled, rejected, deferred and vanished sets, identical per-rule results, identical processing order.
- # Test: `EnrolmentFacts_HasNoViewCarryingField`. Reflection: no property whose name or type could carry views.

**Rules** (pure)

- # Test: `Evaluate_CheapRuleFails_NoHistoryNeeded_RestNotEvaluated`.
- # Test: `Evaluate_VideoCountOverPagingCap_AgeUndeterminableWithoutPaging`.
- # Test: `Evaluate_AllPass_Enrolled_AgeRecorded`.
- # Test: `Evaluate_TwoUploads_Deferred`.
- # Test: `Evaluate_Deferred_Past120Days_NeverReachedMinimumUploads`.
- # Test: `Evaluate_DeferredChannelGrewPast25000_NotRejectedForSize`.
- # Test: `Evaluate_HiddenSubscribers_Rejected`.
- # Test: `Evaluate_OldAccountNewFirstUpload_EnrolledAndFlaggedReused`.
- # Test: `Evaluate_YoungAccount_StillNeedsHistory_FirstUploadKnownWhenEnrolled`.
- # Test: `Evaluate_Boundaries_119And120Days_24999And25000Subs`.
- # Test: `Evaluate_EveryRuleHasAResult`. Every `EnrolmentRule` value appears exactly once in every verdict's reasons.

**Evaluator robustness**

- # Test: `Evaluator_ThrowAfterMetadataStaged_NoRowsForThatChannel_LedgerRowsKept_OthersDecided`.
- # Test: `Evaluator_SameChannelFailsRepeatedly_RejectedAsEvaluationErrorAtMaxAttempts`.
- # Test: `Evaluator_QuotaRefusedMidBatch_UnprocessedKeepStatus_NextRunResumesFirst`.
- # Test: `Evaluator_RateLimited_StopsRun_BucketStillOpen`.
- # Test: `Evaluator_StratumFull_LaterCandidatesRejected_InFoundOrder_WithoutPaging`.
- # Test: `Evaluator_ChannelDisappears_Vanished_StaysInCounts`.
- # Test: `Evaluator_ProcessesInFirstFoundOrder_BatchesOf50`.
- # Test: `EveryDecision_CarriesRulesVersion`.

### 2.5 Status endpoint

- # Test: `Status_CountsByRule_QuotaPerBucket_RetentionHealth`.
- # Test: `Status_FiltersByActiveSource`.
- # Test: `Status_ShowsSkippedApprovalDependentDeletes`.
- # Test: `StatusEndpoint_Returns200_WithOwnDataLabel`. Through `WebApplicationFactory`, as the analytics endpoint tests do.

### 2.6 Files (slice 2)

No tests of its own.

### 2.7 Tests (slice 2)

The stubs above are the full slice 2 list.
