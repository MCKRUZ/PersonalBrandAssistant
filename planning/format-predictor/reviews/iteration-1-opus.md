# Opus review, iteration 1 (condensed record)

Reviewer: Claude Opus subagent (`deep-plan:opus-plan-reviewer`), 2026-12-22.

The external OpenAI review failed with an authentication error (401, invalid key), so this fallback ran. Gemini isn't configured.

Findings, as reported. The integration decision for each is in `../claude-integration-notes.md`.

## Important

| # | Finding |
| --- | --- |
| I1 | The quota ledger shares the caller's scoped DbContext. Its per-call `SaveChanges` flushes the evaluator's half-built channel rows, and the evaluator's `ChangeTracker.Clear()` can drop ledger rows. |
| I2 | One `DerivedMetricsApproved` flag can't express "storage approved" vs "pooling answer received". The owner may flip it on the first approval email. |
| I3 | A dropped environment variable resets approval to false, and the next sweep irreversibly deletes months of data. |
| I4 | A once-a-day sweep with cutoff = now − 30 days lets rows live about 31 days or more, and longer if the host was down. There is no catch-up run. |
| I5 | `RefreshedAt` would be bumped by `batchGetStats`, which doesn't return made-for-kids or category. Those columns would look fresh without being re-read. |
| I6 | 36-month statistics cascade from 30-day metadata, so statistics never actually live past about 104 days. |
| I7 | The orphan rule is ambiguous for channel snapshots, which hang off the derived channel row, not off channel metadata. FK delete behaviour is unstated for decisions and hits. |
| I8 | Exempting fixture rows from retention bypasses compliance: a zero-value or mis-stamped `Source` would be kept forever, and fixtures can pollute prod counts. |
| I9 | The coverage guard checks only entities with a `Source` property, so a new table without one escapes. `DiscoveryRun` is given two classes. |
| I10 | Quota accounting rules are unstated: which outcomes count, bucket closure surviving a restart, `quotaExceeded` vs rate-limit, and ceiling boundaries. |
| I11 | Collecting all failure reasons forces upload paging for channels the free data already rejects. That is the costliest shared-bucket work. |
| I12 | The fast path (young account, no paging) leaves `FirstUploadAt` null, which is exactly the `AgeUndeterminable` condition. |
| I13 | A channel that throws every run is retried first, forever. |
| I14 | Upgrading a relevance find to date-ordered carries its winner-biased `FirstFoundAt` and stratum. |
| I15 | The view-blindness test proves the code never reads views, not that the cohort is unbiased. The subscriber cap and the quitter rule select on outcome; discovery by date favours prolific uploaders; nothing stops future code from using the OAuth client. |
| I16 | The gate test proves the wrapper works, not that DI actually uses it. The spec and the plan disagree on "structural". |
| I17 | `RetentionRun` can't represent "completed with a failed table". There is no "can't delete, don't collect" rule, and failure injection for `ExecuteDeleteAsync` is unspecified. |
| I18 | The existing SQL scripts look generated (`DO $EF$`), so generate this one too, and drop the drift-comparison test. |

## Nits

- N1: Fixed UTC-8 vs Google's real Pacific day.
- N2: Concurrency once there are several collectors.
- N3: The `IOptionsMonitor` "no restart needed" claim doesn't hold for environment-variable config.
- N4: The rules table reads backwards, "days" is undefined, and subscriber counts are rounded.
- N5: `Pending` is undefined.
- N6: The spec says derived data is kept 36 months, unconditionally.
- N7: `playlistItems` publish time vs `videoPublishedAt`.
- N8: Channel titles have no consumer in slices 1–2.
- N9: Two name-based reflection tests; one is enough.
- N10: `batchGetStats` per-minute limit.

## YAGNI

Defer the video tables and video methods to slice 3. Drop `LicensedProvider`, the fixture exemption, relevance runs and the comparison test.

## Pre-existing

- P1: Check the moved Nexus note for the key.
- P2: The key is still in git history.
- P3: Stale pacer comments, no endpoint auth, the poller's wall clock.
