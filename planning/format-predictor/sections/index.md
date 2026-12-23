<!-- PROJECT_CONFIG
runtime: dotnet
test_command: dotnet test PBA.slnx
END_PROJECT_CONFIG -->

<!-- SECTION_MANIFEST
section-01-domain-model
section-02-persistence
section-03-options
section-04-data-seam-fixtures
section-05-quota-and-gate
section-06-retention
section-07-format-seed
section-08-discovery-collector
section-09-enrolment
section-10-status-endpoint
section-11-tracking-domain-persistence
section-12-tracking-options
section-13-video-seam-fixtures
section-14-reading-rules
section-15-tracking-retention
section-16-tracking-step
section-17-sweep-order-status
END_MANIFEST -->

# Implementation Sections Index

Sections 01 to 06 are **slice 1**. Sections 07 to 10 are **slice 2**. Sections 11 to 17 are **slice 3**, planned in `../claude-plan-slice-3.md`. Slice 1 is built, tested and reviewed by the owner before any slice 2 section starts; each slice lives on its own branch.

## Dependency Graph

| Section | Depends On | Blocks | Parallelizable |
|---------|------------|--------|----------------|
| section-01-domain-model | - | 02, 03, 04 | No |
| section-02-persistence | 01 | 05, 06 | Yes (with 03, 04) |
| section-03-options | 01 | 05, 06 | Yes (with 02, 04) |
| section-04-data-seam-fixtures | 01 | 05 | Yes (with 02, 03) |
| section-05-quota-and-gate | 02, 03, 04 | 06, 08 | No |
| section-06-retention | 02, 03, 05 | 08 | No |
| section-07-format-seed | 02 | 08 | Yes |
| section-08-discovery-collector | 05, 06, 07 | 09 | No |
| section-09-enrolment | 08 | 10 | No |
| section-10-status-endpoint | 09 | 17 | No |
| section-11-tracking-domain-persistence | 10 | 13, 15, 16 | No |
| section-12-tracking-options | 10 | 13, 14, 16 | Yes (with 11) |
| section-13-video-seam-fixtures | 11, 12 | 16 | Yes (with 14, 15) |
| section-14-reading-rules | 12 | 16 | Yes (with 13, 15) |
| section-15-tracking-retention | 11 | 16 | Yes (with 13, 14) |
| section-16-tracking-step | 13, 14, 15 | 17 | No |
| section-17-sweep-order-status | 16 | - | No |

## Execution Order

1. section-01-domain-model
2. section-02-persistence, section-03-options, section-04-data-seam-fixtures (after 01)
3. section-05-quota-and-gate (after 02, 03, 04)
4. section-06-retention (after 05). **Slice 1 review stop.**
5. section-07-format-seed (slice 2 branch)
6. section-08-discovery-collector (after 05, 06, 07)
7. section-09-enrolment (after 08)
8. section-10-status-endpoint (after 09). **Slice 2 review stop.**
9. section-11-tracking-domain-persistence, section-12-tracking-options (slice 3 branch, after PR 65 is merged)
10. section-13-video-seam-fixtures, section-14-reading-rules, section-15-tracking-retention (after 11, 12)
11. section-16-tracking-step (after 13, 14, 15)
12. section-17-sweep-order-status (after 16). **Slice 3 review stop.**

## Section Summaries

### section-01-domain-model
The nine FormatPredictor entities in `src/PBA.Domain/Entities/FormatPredictor/`, the ten enums in `src/PBA.Domain/Enums/`, and the `EnrolmentReasonResult` record. Fields only; no behaviour.

### section-02-persistence
One EF configuration per entity, indexes, check constraints, cascade/restrict rules, `DbSet`s on `ApplicationDbContext` and `IAppDbContext`, `IDbContextFactory` registration, the `AddFormatPredictor` migration and the generated idempotent prod SQL script. Postgres tests for migration, constraints and cascades.

### section-03-options
`FormatPredictorOptions` with nested Quota, Retention, Enrolment and Discovery options; `FormatPredictorOptionsValidator`; `ValidateOnStart` binding; the all-off `appsettings.json` section; the Pacific time-zone startup check.

### section-04-data-seam-fixtures
`IPublicChannelDataSource`, its records and error codes; `SyntheticWorld` (seeded, deterministic, `FIXTURE_` IDs, hidden views); `FixturePublicChannelDataSource`.

### section-05-quota-and-gate
`QuotaDay`, `IQuotaGuard` and `QuotaGuard` (own context, semaphore, exact accounting rules), `MeteredPublicChannelDataSource`, `ApprovalGatedPublicChannelDataSource`, `PublicChannelDataSourceFactory`, `AddFormatPredictorDependencies`, composition and architecture tests.

### section-06-retention
`RetentionPolicy` (pure), `RetentionRegistry`, `RetentionSweeper` with per-table isolation and the downgrade guard, `FormatPredictorRetentionService` (startup then hourly, regardless of `Enabled`), `RetentionHealth`, and the every-entity-has-a-rule coverage test.

### section-07-format-seed
`format-definitions.json` (about 40 formats, dull ones included, ratings proposed) and `FormatDefinitionSeedService`, which adds missing keys and never overwrites edits.

### section-08-discovery-collector
`FormatPredictorCollectorService` (the only caller of the data source; daily, only when enabled and retention is healthy), `DiscoveryPlanner` (emptiest strata first) and the date-ordered discovery step that writes runs, hits and candidates.

### section-09-enrolment
Pure `EnrolmentRules` with `EnrolmentFacts` and `EnrolmentVerdict`, and `EnrolmentEvaluator` (first-found order, one save per channel, attempts cap, vanished handling, clean stop on quota errors). Includes the view-blindness test.

### section-10-status-endpoint
`GetFormatPredictorStatus` MediatR query and `GET /api/format-predictor/status`: flags, quota per bucket, last retention run, collector health, per-stratum counts for the active source.

### section-11-tracking-domain-persistence
The seven slice 3 entities (outcome rows keyed by video and day) (`CohortVideo`, `CohortVideoMetadata`, `CohortVideoFlags`, `CohortVideoText`, `CohortVideoSnapshot`, `CohortVideoOutcome`, `CohortChannelTracking`), enums `VideoTrackingStatus` and `ReadingStatus`, EF configurations with `FIXTURE_` check constraints, cascades and indexes, `DbSet`s, the `AddFormatPredictorTracking` migration and its idempotent SQL script.

### section-12-tracking-options
`FormatPredictorTrackingOptions` (the `Tracking` block), `Quota.BatchGetStatsPerMinute`, validator rules (including `ExistenceRecheckDays` below the confirmation limit), the defaults-only `appsettings.json` block, and the plain `TrackingThresholds` mirror for Application.

### section-13-video-seam-fixtures
`GetVideoStatsAsync` / `VideoStats` and `GetVideoDetailsAsync` / `VideoDetails` on the data seam; gate, meter and `PerMinutePacer`; the fixture source; synthetic world changes (growth curve, durations, flags, titles, vanish times, future uploads) on a separate random stream, with a test that slice 2 worlds are unchanged.

### section-14-reading-rules
Pure Application rules: `DayReading.Resolve` for day 7 and day 14 (not yet, on time, late, missing), `ReadingResult`, `ViewCountEpoch.Classify`, `LikelyShortRule`. Table-driven tests only.

### section-15-tracking-retention
Retention rules for the seven tables: own clocks, the approved statistics rule keyed on the video's `LastConfirmedAt`, next-run deletion of all raw video rows for a vanished video or channel, children before parents, and the coverage test.

### section-16-tracking-step
`TrackingPlanner`, `VideoSettler`, `ChannelVanishRule` and `TrackingStep`: daily stats reads with day rows written in the same save as the reading that resolves them, stored confirm checks (`AbsentSince`) and miss rules, disappearance facts (`LastSeenAt`, `AbsentSince`, `VanishedAt`), the all-or-nothing channel vanish, uploads checks and coverage, video registration and `SettleBy`, the deadline settle pass, per-video and split fallbacks, per-bucket stops. Also the `EnrolledAt` switch in slice 2's stratum counts.

### section-17-sweep-order-status
`ExistenceSweepStep` (per-row clocks, enrolled and non-vanished only), the collector step order (discovery, tracking, sweep, enrolment) and the starvation tests, the twin-world view-blindness test over full passes, and the wider status report.

