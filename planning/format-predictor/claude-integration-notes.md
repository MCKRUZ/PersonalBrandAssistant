# Integration notes: review iteration 1

Source: `reviews/iteration-1-opus.md`. All 18 important findings were checked against the plan; 17 are adopted in full and one in part. Three facts were verified before acting on them:

| Fact | Verdict |
| --- | --- |
| P1: the Nexus note that was moved into local memory holds the key | **Clean.** A search for the key and for key-shaped strings found none. (Local findings outside this repo were reported to the owner directly.) |
| I18: the repo's SQL scripts are EF-generated | **Yes.** All 6 `scripts/migrate-add-*.sql` carry the `DO $EF$ … __EFMigrationsHistory` idempotent shape, with hand-added comments. |
| I10: Google charges failed requests | **Yes.** The quota page says all requests, including invalid ones, cost at least one point. |

## Adopted

| # | Change to the plan |
| --- | --- |
| I1 | The quota guard writes through its own short-lived context from `IDbContextFactory<ApplicationDbContext>` (newly registered alongside the existing scoped context) and commits immediately. The evaluator saves each channel once, at the end. New test: a mid-channel throw leaves no channel rows but keeps the ledger rows. |
| I2 | Revised after owner review (2026-12-22): `DerivedMetricsApproved` means "YouTube approved the Analytics & Reporting use case"; the cross-owner answer is not a precondition. A non-empty `ApprovalReference` is still required, so a casual flip is impossible. No third flag. |
| I3 | Downgrade guard. If the last completed retention run was approved and the current config isn't, the sweeper applies only the clocks that don't depend on approval (text and metadata), skips the approval-dependent deletes, and reports it, until `ConfirmApprovalRevoked=true` is set. A real revocation becomes a deliberate act. |
| I4 | The sweeper runs at startup and then hourly. Each cutoff is the limit minus a configured safety margin (default 1 day), and the validator checks limit + margin against the policy ceiling. Boundary tests cover it. |
| I5, I6, I7 | **Restructured.** ID-only "key" rows (`CohortChannel`, and later `CohortVideo`) are the parents. Metadata rows and statistics rows are separate children of the key row, so the metadata clock can never delete statistics. Statistics for an item are deleted only when the item is confirmed gone (`Vanished`), or by their own clock. A monthly existence check (batch-stats bucket for videos, one `channels.list` per 50 channels) meets the policy's "verify every 30 days it still exists" duty for the life of stored statistics. A metadata row's `RefreshedAt` may be set only when every column in it was re-read; columns from different calls live in different rows. |
| I8 | The fixture exemption is removed: fixtures follow the same clocks, and tests control age through `TimeProvider`. `DataSource` gets zero value `Unknown`, treated as live. There is a DB check constraint that fixture rows have `FIXTURE_` IDs. `Enabled=true` with `Source=Fixture` is rejected in the Production environment. All counts filter by the active source. |
| I9 | Coverage guard: **every** entity in the FormatPredictor namespace must have a registry entry (`Own` declared explicitly), with a non-nullable timestamp property. `DiscoveryRun` is classed `Derived` only. |
| I10 | Accounting rules are written into the plan: every ledger row counts whatever its outcome; a refused reservation writes nothing; closure is derived from a persisted `QuotaExceeded` row; only `quotaExceeded` closes a bucket, and only that method's bucket; `used + cost == ceiling` is allowed. The tests named in the review are added. |
| I11 | The cheap rules (account age fast path, subscribers, video count) run first. If they already reject, there's no paging, and the unevaluated rules are recorded as `NotEvaluated`. If `VideoCount` exceeds max pages × 50, the decision is `AgeUndeterminable` without paging. |
| I12 | Young accounts are paged too. They have few uploads, so it's usually one page, and `FirstUploadAt` is always known for an enrolled channel. Test added. |
| I13 | `MaxEvaluationAttempts` is configurable, then `Rejected` with `EvaluationError`, kept in counts. |
| I14 | **Relevance-ordered discovery is dropped from slice 2.** The owner's spec says those finds "may be stored"; nothing needs them yet. The frame field and upgrade logic go with it. It can come back later, with the reset-on-upgrade rule the review describes. |
| I15 | Code: record each hit's channel `VideoCount` at discovery, and age at enrolment. Split `NeverReachedMinimumUploads` from `TooOld`. Add an architecture test: nothing in FormatPredictor references `IYouTubeApiClient` or `Google.Apis.*`. The structural "throw if stats are read during enrolment" check moves to slice 3, where those methods first exist. **The selection-on-outcome point is an owner question (Q8)**: the spec's own subscriber cap and 3-upload minimum select on success. |
| I16 | The spec wording is reconciled ("enforced by the composition, proved by a test"). New composition test: build the real container and assert the resolved graph and that no unwrapped live source is registered. |
| I17 | `RetentionRun` gains `FailedTables` (jsonb). Failure is injected with a `DbCommandInterceptor` that fails one table's `DELETE`. Rule: "can't delete, don't collect". The live gate and the collector refuse to run if the last completed retention run is older than 26 hours or had failed tables; the status endpoint shows it. |
| I18 | The SQL script is generated with `dotnet ef migrations script --idempotent` for the one migration, with a hand-added header comment, matching repo practice. The comparison test is dropped. |

## Nits

| # | Decision |
| --- | --- |
| N1 | Adopted. The quota day uses the `America/Los_Angeles` IANA zone through `TimeZoneInfo`. A test proves the ID resolves, with the boundary checked in summer and winter. Google's `quotaExceeded` stays the backstop. The pacer's fixed UTC-8 is left alone. |
| N2 | Adopted. One hosted collector service runs the steps in sequence (retention is separate). The singleton guard serializes reservations with a `SemaphoreSlim`. The doc comment warns that a second machine with flags on is a second collector on the same project. |
| N3 | Adopted. The "no restart" claim is removed; the real kill switch is a restart. `IOptionsMonitor` stays, because it costs nothing. |
| N4 | Adopted. The table is rewritten as "fails when". Days are whole elapsed 24-hour periods. The note that the API rounds subscriber counts is recorded. |
| N5 | Adopted. `Pending` is dropped; `Deferred` is the status. |
| N6 | Adopted. Spec fixed. |
| N7 | Recorded as a slice 6 note (`contentDetails.videoPublishedAt`). The fixture's `UploadItem.PublishedAt` is defined as the video's publish time now. |
| N8 | Adopted. `CohortChannelText` is dropped from slices 1–2. |
| N9 | Adopted. One reflection tripwire, on `EnrolmentFacts`. |
| N10 | Recorded for slice 3. |

## YAGNI

Adopted:

- the video tables (`CohortVideo` and its children), `GetVideoStatsAsync` and `GetVideoDetailsAsync` move to slice 3; their *design* (key / metadata / statistics split) is fixed now in the plan so slice 3 can't drift;
- the `LicensedProvider` enum value is dropped;
- `ViewCountEpochs` move to slice 3, which first uses them. The dates stay in `policy-notes.md`.

## Not adopted

None outright. I2 is adopted in part: a stricter definition and a required reference, rather than a third flag, because the owner specified two flags.
