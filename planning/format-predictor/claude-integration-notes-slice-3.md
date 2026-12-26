# Slice 3 plan: review round 1 and what changed

Reviewer: an independent plan reviewer (deep-plan opus-plan-reviewer), round 1 of at most 3, on revision 1 of `claude-plan-slice-3.md`. Result: 16 important findings and 14 nits. Every important finding is integrated in revision 2. Where a finding made a claim about the code or an outside fact, it was checked first; "Verified" below means it was read in the code or the vendor's documentation.

## Important findings

| # | Finding | Checked | What changed in revision 2 |
| --- | --- | --- | --- |
| I1 | The plan said a 2-day outage gives a late reading. Readings land at day n plus a time-of-day offset, so two skipped days give about 16 days plus the offset: missing. A daylight-saving change or restart can make a reading late with no outage. | Arithmetic | Owner-decision table spells out one skip = late, two = missing; 3.3 tests pin the offset. |
| I2 | "Two misses on different quota days" can be two misses an hour apart across Pacific midnight, or two in one day after a restart. Vanish deletes data for good. | Reasoning | `LastMissAt` stored; a second miss needs a later quota day and at least 20 hours (point 8, option `MinHoursBetweenMisses`). |
| I3 | Error responses and near-empty batches would count as misses; a wrongly vanished video was never detected. | Google documents batchGetStats as "intentionally not atomic" (Verified, SDK docs) | Failed calls and batches returning under half their IDs count no miss; `ReappearedAt` records a vanished video seen again (point 8). |
| I4 | One bad row failing a batch save would drop 49 good rows. | Reasoning | Per-video retry on save failure; bisect on repeated call failure (point 9). |
| I5 | Stratum caps count `Status == Enrolled`; once the sweep can vanish an enrolled channel, its slot frees and a replacement is enrolled, selecting on outcome. | Verified: `DiscoveryStep.cs:74`, `EnrolmentEvaluator.cs:37` | Switch to `EnrolledAt != null` everywhere (point 3) plus a test. |
| I6 | Step order put enrolment before the sweep, so enrolment could use the Shared quota the sweep needs to keep data alive. | Reasoning | Order is discovery, tracking, sweep, enrolment (point 1), pinned by a test. |
| I7 | The starvation argument was wrong: day-14 reads use the BatchGetStats bucket, which enrolment never touches. | Verified: quota buckets in `FormatPredictorQuotaOptions` | Point 1 rewritten bucket by bucket; two starvation tests; quota stops are per bucket. |
| I8 | The plan was inconsistent about which raw rows go when a video vanishes. | Read both sections | One rule: vanished video or vanished channel, all four raw tables deleted at the next hourly run (point 4). |
| I9 | With the default (unapproved) flags, a channel row is deleted at 29 days, inside the observation window. | Verified: retention clock keyed on `FirstFoundAt` | Point 11: lifecycle tests run approved, one unapproved test checks on-time deletion, and the dev-run limit is stated. |
| I10 | Model B needs early views; raw snapshots of vanished videos are deleted, so model B would train only on survivors. Made-for-kids is also lost. | Reasoning against `policy-notes.md` 2.2 | Day-7 flags on the outcome row (point 5); made-for-kids loss named as risk 6 and a later-slice note. |
| I11 | "Median" is undefined once only yes/no flags are stored. | Reasoning | Proposed default in the owner table; open owner question Q10 in `claude-interview.md`. |
| I12 | A channel whose uploads check always failed looks the same as one that stopped posting. | Reasoning | `CohortChannelTracking` coverage record (point 6). |
| I13 | A video's clock depended on its first successful stats read, so a video whose reads kept failing could never settle. | Reasoning | Settle-by from the uploads page publish time; batchGetStats wins once present, mismatches logged (point 7). |
| I14 | The sweep picked work by one shared date, so rows with different clocks could lapse. | Reasoning | Each row refreshed by its own `RefreshedAt` (point 10); tracking retries missing details daily. |
| I15 | The plan said the Shorts error rate could be measured in slice 4. `policy-notes.md` section 5 says only on own channels, via the Analytics `creatorContentType` dimension. | Verified: policy notes; `creatorContentType` in Google's Analytics API dimensions page; 3-minute Shorts limit in YouTube Help | Point 12 corrected; measurement moves to slice 8; slice 4 hand-check left as a slice 4 question. |
| I16 | Tests can't watch videos appear, because the generator clamps uploads to the anchor time. | Verified: `SyntheticChannelGenerator.cs` | Generator change listed explicitly, on a separate random stream, with a test that slice 2 worlds are unchanged. |

## Nits

| # | Nit | Change |
| --- | --- | --- |
| N1 | Sections 11 to 17 not written yet. | Plan now says they are written after owner approval. |
| N2 | Slice 2 tests and doc comment that pin step lists need updating. | Listed under "Slice 2 files changed". |
| N3 | Outcome row needs its own timestamp and key. | PK `CohortVideoId`, `SettledAt`. |
| N4 | Skip videos that already have today's snapshot before calling the API. | Stated in `TrackingStep`. |
| N5 | Quota numbers disagreed with `policy-notes.md` 3.3 (about 600 batch calls a day, not 60). | Risk 4 corrected. |
| N6 | Uploads checks had no end. | Stop at `ObservationDays` + `UploadsGraceDays`. |
| N7 | Store the level values with the flags. | On the outcome row. |
| N8 | The pacer must not wait inside the quota guard's lock. | Point 14. |
| N9 | Likely-Short needs an unknown value. | `LikelyShort` nullable; unknown bucket in slice 5. |
| N10 | New synthetic traits must not shift existing random draws. | Separate stream (I16). |
| N11 | A video first found after its settle-by time. | Created and settled `Missing` at once. |
| N12 | No `Pending` outcome state needed. | Outcome rows exist only once settled. |
| N13 | Epoch dates need a defined instant. | 00:00 UTC; boundary-day windows flagged. |
| N14 | PR 65 not merged. | Risk 7; no slice 3 code until merged. |

## Not integrated

None.

# Round 2 (revision 2 to revision 3)

Same reviewer type, given the round 1 findings as already reported and asked to check only the fixes. It confirmed I1, I2, I4, I6, I7, I9, I11, I12, I14, I15 and I16 as fixed, and re-checked the code claims those rest on. It found that the fixes for I3, I5, I8/I10 and I13 were partial and had opened new gaps.

| # | Finding | What changed in revision 3 |
| --- | --- | --- |
| R2-1 (important) | The "under half returned" rule meant batches of 1 or 2 could never count a miss, and point 9's split produces exactly such batches. A deleted video would settle `Missing` instead of `VideoVanished`, and under Q10 drop out of the denominator. | The suspect rule applies only to batches of at least `PartialBatchMinSize` (10). A suspect batch writes what it returned, counts no misses, and does not trigger the split. Test covers a batch of one. |
| R2-2 (important) | Day-7 flags "held in memory" can't survive the 7+ passes and restarts before settling, and the outcome row had no day-7 status or age. | Day-7 status, age and nullable flags stored; both results computed from stored snapshots when the outcome is written. Restart test added. |
| R2-3 (important) | A vanish and its outcome in separate saves let a retention run delete the snapshots in between, losing day-7 results for the channels that failed. | Same-save rule for all vanish paths through one `VideoSettler`; test runs retention between passes. |
| R2-4 (important) | With `EnrolledAt != null`, vanished channels stayed in tracking and piled up failed uploads checks, so slice 5 would exclude them as "poorly watched". | Tracking and sweep use `EnrolledAt != null && Status != Vanished`; not-found uploads checks queue a channel check instead of counting a failure; coverage closes on vanish. |
| R2-5 (important) | "Or its absence" made the sweep pick up candidates (spending Shared quota before enrolment) and vanished videos (re-fetched daily, raw rows rewritten and deleted). | Sweep limited to enrolled, non-vanished channels and their non-vanished videos. Vanished videos are never read again; reappearance is noticed only on uploads pages. |
| R2-6 (important) | `SettleBy` was never recomputed when the stats publish time replaced the uploads-page time, so a video could settle `Missing` a day early. | Recomputed on the first stats response; `DayReading_Resolve` case added. |
| R2-7 (nit) | Enrolled channels vanished on one omission, on an unverified "atomic" claim. | Claim marked Unverified; enrolled channels get the two-miss rule in the sweep. Candidates unchanged. |
| R2-8 (nit) | Cascading deletes mean outcome and tracking rows go on their parent's earlier clock. | Stated in point 4. |
| R2-9 (nit) | Miss bookkeeping gaps; uploads checks called a hard deadline. | Only a counted miss updates `LastMissAt`; rules apply to sweep reads too; point 1 corrected. |

## Not integrated (round 2)

None.

# Round 3 (revision 3 to revision 4)

Final round allowed. The reviewer confirmed R2-2, R2-5, R2-6, R2-7, R2-8 and R2-9, but found 4 important gaps and 2 nits. Three of the four important gaps sit in one area: deciding a video or channel was deleted. Each round had patched that area with another rule, and each rule opened a new case. Revision 4 replaces the rules with one route instead of adding a fifth.

| # | Finding | What changed in revision 4 |
| --- | --- | --- |
| R3-1 (important) | Tracking's not-found uploads check led to a channel check with no two-miss rule and no same-save outcomes. | One `ChannelVanishRule` routine for every enrolled-channel check (sweep and tracking), with the two-miss rule and outcomes in the same save. Test on the tracking path. |
| R3-2 (important) | `VideoSettler` read "stored snapshots", but the reading that triggers settling is added in the same unsaved batch, and a database query would not see it. | The caller passes the full reading list; test with the settling reading and the outcome in one save. |
| R3-3 (important) | A video deleted before day 7 got day-7 `Missing`, mixing "deleted" with "our reads failed". | Day-7 status `VideoVanished`, levels counted as not reached. |
| R3-4 (important) | A large batch returning under half was "suspect" forever, so a creator deleting many videos at once could hide every deletion. | Suspect-batch rule and `PartialBatchMinSize` removed. Every `batchGetStats` omission goes to a `videos.list` confirm check on the omitted IDs; only a confirmed omission is a miss. |
| R3-5 (nit) | A not-found uploads check on a channel that still exists counted nowhere. | Counts as a successful check that found no videos; behaviour to confirm against the live API in slice 6. |
| R3-6 (nit) | The day-7 tolerance was not owner-approved; option text and planner priority covered day 14 only. | Owner question Q11; option text and planner cover both deadlines. |

## Not integrated (round 3)

None. Revision 4 has not been reviewed: the three-round limit was reached, so the owner decides whether a fourth round runs.

# Round 4 (owner-allowed, deletion handling only; revision 4 to revision 5)

The owner allowed one more round after round 3. It was aimed only at how a deletion is detected and what happens around it, and found 5 important gaps and 1 nit. Every one came from the same coupling: a video's result was only right if its deletion was confirmed before its deadline, in the same save, ahead of quota stops, restarts and retention runs. Revision 5 removes the coupling. Results and disappearances are recorded separately and combined in slice 5 by one rule.

| # | Finding | Resolution in revision 5 |
| --- | --- | --- |
| R4-1 (important) | Pending confirm checks lived only in memory and ran after the uploads checks, so a Shared quota stop or a restart dropped them and a deleted video settled `Missing`. | `AbsentSince` stored in the stats save; confirm checks are the first Shared work. A late confirmation no longer changes any result anyway (removed by construction). |
| R4-2 (important) | `SettleBy` could pass with one miss pending; the write-once outcome then said `Missing` forever. | Removed by construction: no reading status depends on a vanish. Slice 5 classifies from `AbsentSince` and `VanishedAt`, whenever they were written. Test: deletion confirmed after the day-14 row. |
| R4-3 (important) | A failed channel-vanish save meeting the per-video retry could leave videos neither tracked nor settled; outcome key collisions were likely. | Channel vanish writes no outcomes, only statuses, in one all-or-nothing save retried next run. `VideoSettler` writes a row only if none exists (database and unsaved changes). |
| R4-4 (important) | A not-found error for a batch of deleted IDs counted as a failed call, so no miss, and triggered the split. | Empty result or not-found = all omitted, sent to the confirm check; only transport, server, rate and quota errors are failures. Fixture models both; slice 6 confirms which is real. Split applies to confirm calls. |
| R4-5 (important) | Details fetch was not limited to non-vanished channels, so finished videos of vanished channels were re-fetched daily and raw rows rewritten. | Channel vanish marks all its videos `Vanished`; details fetch limited to non-vanished videos of non-vanished channels. |
| R4-6 (nit) | Confirm-check returns unspecified; private and unlisted cases unaddressed. | Return sets `LastSeenAt` and `LastConfirmedAt`; "exists but no stats" counted; "vanished" reported as "removed or made private" (risk 8, Q10 note). |

Also from the redesign: outcome rows are now one per (video, day), each written in the same save as the reading that resolves it, which removes the round 3 R3-2 and R3-3 machinery (`VideoVanished` reading status dropped).

## Not integrated (round 4)

None. Revision 5 has not been reviewed.
