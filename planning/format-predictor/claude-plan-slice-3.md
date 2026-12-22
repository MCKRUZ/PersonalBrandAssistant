# Format Predictor: implementation plan, slice 3 (daily tracking on fixtures)

Revision 4, 2026-12-22.

This plan extends `claude-plan.md` (slices 0 to 2). Read that plan's "What this is", section 1.1 (data classes) and section 2.2 (one collector service) first. Everything here keeps their rules.

Revisions 2 to 4 fold in three rounds of independent review: 16 important findings and 14 nits in round 1, 6 and 3 in round 2, and 4 and 2 in round 3. Round 3 was the last round allowed, and revision 4's changes have not been reviewed. `claude-integration-notes-slice-3.md` lists each finding and what changed. Sections 11 to 17 in `sections/` will hold the build detail. They are written after the owner approves this plan.

## What slice 3 delivers

The handoff's slice table sets the scope.
- **Delivers:** daily tracking on fixtures.
- **Done when:** a missed day or a failed channel doesn't corrupt other rows.

For every **enrolled** channel, slice 3:
- finds each new video the channel posts during its first 60 days in the sample;
- reads each such video's views once a day until its day-14 result is settled;
- stores the settled result as our own derived flags.

It also adds the existence check that YouTube's rules require. Every 25 days, the check confirms that each stored channel and video still exists and refreshes its stored details, so nothing passes a 30-day clock unrefreshed.

Like slices 1 and 2, slice 3 runs on synthetic `FIXTURE_` data only and makes no live YouTube call. Both flags stay off by default.

### Owner decisions this slice rests on

| Decision | Status |
| --- | --- |
| **Day-14 reading rule.** Use the first reading taken at least 14 days after publishing. If it is between 15 and 16 days old, keep it, record its real age and mark it **late**. If no reading lands by exactly 16 days, the result is **missing**. Missing results are counted and shown, never dropped. | Owner, 2026-12-22 (Q9) |
| **What the rule covers in practice.** The collector reads once per quota day at a roughly fixed time. A video's first reading at or past 14 days lands at 14 days plus that time-of-day offset, so it is on time. **One** skipped day makes it late. **Two** skipped days push it past 16 days, so it is missing. A daylight-saving change or a restart can make a reading late with no outage at all. Late readings are stored with their real age, so nothing is hidden. | Consequence of Q9, stated for the owner |
| **Day-7 result uses the same 2-day tolerance.** On time from 7 to 8 days, late from 8 to 9, missing past 9. Two days is a larger share of 7 days than of 14, so a late day-7 reading overstates early views more. The real age is stored either way. | **Proposed, owner to confirm (Q11)** |
| **Median definition.** The handoff's outcome is "the channel's median video has at least 10,000 views at 14 days". Slice 3 stores yes/no flags, not view counts, so the median must be defined now. **Proposed default:** a channel reaches a level when **at least half** of its settled videos reach it, which is the upper median. With two videos at 2,000 and 17,000, that counts as reaching 10,000. The averaged median (9,500) would not. Missing results are left out of the count and shown beside it. A video deleted before day 14 counts as not reaching the level. | **Open, owner question Q10** |
| **Outcome definition, Shorts split, vanished items count as outcomes.** | Handoff sections 5 and 6; `policy-notes.md` 2.2 |

The channel-level result (the median across a channel's videos) is computed in slice 5. Slice 3 stores what slice 5 needs and fixes the median definition by what it stores.

## Why the design looks the way it does

1. **Order the daily steps by what can't wait.** The collector runs its steps one after another, sharing each quota bucket for the day. The order becomes **discovery, tracking, existence sweep, enrolment**. A test pins this order.
   - Discovery uses only the Search bucket, so it competes with nothing.
   - Tracking's daily readings and the sweep both have hard deadlines. A missed day-14 reading is gone for good. A missed re-check lets a 30-day clock delete stored data that slices 5 and 7 need, including the uploads playlist ID that tracking itself depends on. Tracking's uploads checks have no hard deadline, because `UploadsGraceDays` covers a day's delay, but a skipped check still delays every reading of the videos it would have found, so they go before enrolment too.
   - Enrolment is the one step that can wait. A candidate channel not evaluated today is evaluated tomorrow, at no cost.

   The buckets matter here:
   - Day-14 readings use the **BatchGetStats** bucket, which enrolment never touches. So the ordering protects them only from the sweep, and inside tracking urgent readings go first.
   - What the ordering protects from enrolment is the **Shared**-bucket work: tracking's new-upload checks and video details, and the sweep's `channels.list` and `videos.list` calls.

   Two tests prove it. One starves BatchGetStats and checks that urgent readings were done first. The other starves Shared and checks that the uploads checks and the sweep ran before enrolment.

   A quota stop in one bucket stops only that bucket's work. The step carries on with work in other buckets.

2. **View-blindness keeps holding now that views are stored.**
   - `EnrolmentFacts` still has no field that can carry a view count. Its tripwire test is unchanged.
   - A test runs discovery and enrolment against a source whose video methods throw. Any call from those steps fails it.
   - The twin-world test now runs whole collector passes, tracking included, on two worlds that differ only in views. Enrolment decisions must match exactly. The stored readings must differ, which proves the worlds really differed.

3. **"Was enrolled" means `EnrolledAt` is set, not `Status == Enrolled`.** Slice 2 counts a stratum's enrolled channels by current status. That was safe there, because nothing ever moved an enrolled channel to another status. In slice 3 the sweep can mark an enrolled channel `Vanished`. That would free its slot, and a replacement channel would be enrolled. The sample would then be shaped by which channels disappeared, which is selection by outcome. So stratum capacity (in `EnrolmentEvaluator` and `DiscoveryStep`) and the status counts switch to `EnrolledAt != null`. Tracking and sweep work use a narrower test, `EnrolledAt != null && Status != Vanished`: a vanished channel has nothing left to watch, and checking it daily would only pile up failed checks (point 6). The status report shows enrolled channels that later vanished as their own count. This changes two slice 2 files. A slice 2 test is extended to vanish an enrolled channel and check that no replacement is enrolled.

4. **Raw YouTube data and our own results live in separate rows.** Section 1.1's rule holds: one retention class and one clock per table.

   | Table | Class | Filled by | Clock |
   | --- | --- | --- | --- |
   | `CohortVideo` (key row) | Derived | tracking | 30 days unapproved, 36 months approved, from `FirstSeenAt` |
   | `CohortVideoMetadata` (publish time, duration) | Metadata | `videos.batchGetStats` | 30 days from `RefreshedAt` |
   | `CohortVideoFlags` (made for kids, category) | Metadata | `videos.list` | 30 days from `RefreshedAt` |
   | `CohortVideoText` (title) | Text | `videos.list` | 30 days from `RefreshedAt`, always. First use of the `Text` class. |
   | `CohortVideoSnapshot` (views, likes, comments; one per quota day) | Statistics | `videos.batchGetStats` | 30 days unapproved. Approved: 36 months while the video's `LastConfirmedAt` is within 30 days. |
   | `CohortVideoOutcome` (our day-7 and day-14 results) | Derived | tracking | 30 days unapproved, 36 months approved, from its own `SettledAt` |
   | `CohortChannelTracking` (our record of how well each channel was watched) | Derived | tracking | Same, from its own `StartedAt` |

   Every video table hangs off `CohortVideo`, and `CohortVideo` and `CohortChannelTracking` hang off `CohortChannel`, all with cascading deletes. So a child row lives no longer than its parent: its effective clock is the earlier of its own and its parent's. That errs on the side of deleting sooner, which the rules allow. The "own clock" column says when a row goes if its parent is still kept.

   **Vanished means raw data goes at the next hourly retention run, for all four raw tables.** That applies when a video is vanished, and when its channel is. The existing vanished-parent delete for channel snapshots is the model. Revision 1 deleted only snapshots this way, and said otherwise in another section.

   **A vanish and its outcome are saved together.** Whatever marks a tracked video vanished writes its `VideoVanished` outcome in the **same save**. That covers a second counted miss in tracking, and the sweep vanishing a channel, which writes outcomes for every unsettled video of that channel in that save. Otherwise an hourly retention run between two saves could delete the snapshots the outcome's day-7 flags come from. One helper, `VideoSettler`, builds outcomes for all paths, and a test runs retention between the vanish and the next pass.

5. **The outcome row holds our judgement, never YouTube's number.** One row per settled video, keyed by the video, written once and never changed. It holds:
   - the reading status: `OnTime`, `Late`, `Missing` or `VideoVanished`;
   - the real age of the reading in hours;
   - yes/no flags for each level;
   - the levels themselves, so a later config change can't silently change what stored flags mean;
   - the view-count epoch, and whether the 14-day window crossed an epoch change;
   - the likely-Short guess, or unknown.

   It also holds a **day-7 result**: its own status (`OnTime`, `Late`, `Missing`), its own age in hours, and yes/no flags at the same levels. The flags are empty when the day-7 status is `Missing`. The same rule as day 14 applies, shifted to day 7: the first reading at least 7 days old, late from 8 days, missing past 9. Both results are computed from the readings when the outcome row is written, never held in memory between passes, so a restart loses nothing. A video that vanishes before its day-7 result exists gets day-7 status `VideoVanished`, with every level counted as not reached, matching Q10. That keeps "deleted" apart from "our reads failed", so model B keeps the early failures. Model B (slice 7) uses the first 7 days of views. Raw snapshots of a vanished video are deleted at once, so without day-7 flags model B would lose exactly the channels that failed. That is survivor bias in training. Flags are coarser than counts. The raw daily readings stay in `CohortVideoSnapshot`, under the statistics clock, for videos that survive.

   **Not kept for vanished videos: made-for-kids and category.** They are YouTube metadata, not derived figures, so they can't outlive their 30-day clock or a vanish. Model A (slice 7) will treat them as unknown for vanished videos. This is named in "Notes for later slices" so it isn't discovered late.

6. **The channel coverage record separates "posted nothing" from "never checked".** Slice 5 counts a channel that stops posting as a failure. A channel whose uploads check failed every day would also end its window with no videos, and would wrongly look like the same failure. `CohortChannelTracking` counts each enrolled channel's successful and failed uploads checks and its last successful check, and marks when its window closed. Slice 5 can then exclude, or flag, channels that were never properly watched.

   A channel that disappears must not count as "poorly watched", or slice 5 would remove exactly the channels that failed. So:
   - an uploads check that comes back not-found is not a coverage failure; it queues the channel for a `channels.list` check in the same pass, and the channel-vanish rule (point 8) decides;
   - only errors, rate limits and quota stops count as failed checks;
   - if the channel check finds the channel still there, the day counts as a successful check that found no videos (YouTube may answer not-found for an uploads list with no public videos; Moderate confidence, to be confirmed against the live API in slice 6);
   - the coverage record closes when the channel vanishes, and slice 5 treats a vanished channel as an outcome, never as poor coverage.

7. **A video's clock starts from a time we hold before its first stats read.** The uploads page gives each video's publish time the moment it is seen. Tracking uses it to decide whether the video is in the channel's window, and stores a derived **settle-by** time on the key row: publish time + 14 + 2 days. So a video whose stats reads keep failing still settles as `Missing` on time and is never stuck. Once `batchGetStats` returns, its publish time wins for the reading's age, and `SettleBy` is recomputed from it in the same save. Otherwise a video whose uploads-page time was a day early would settle `Missing` at 15 days of true age, when the Q9 rule allows a late reading until 16. If the two times differ by more than an hour, a warning is logged and counted in the status report.

8. **A disappearance is confirmed before it is believed, by one route only.** Google documents `batchGetStats` as "intentionally not atomic": a batch can come back missing some items with no error. So an omission from `batchGetStats` is **never** a miss by itself. Instead:
   - the rows a batch did return are written as usual;
   - every omitted ID is queued for a **confirm check** in the same pass: a `videos.list` call (Shared bucket, 1 unit per 50 IDs) on just the omitted IDs;
   - a video that `videos.list` also omits records one miss; a video it returns is not missed, and its count resets;
   - a failed call of either kind (error, rate limit, quota) counts no miss;
   - a miss counts only if it is on a later quota day than the last counted miss **and** at least 20 hours after it. `CohortVideo.LastMissAt` is stored for this, and only a counted miss updates it. Without it, a restart could count two misses in one day, or two misses an hour apart across Pacific midnight. That would delete the video's data for no reason, and the deletion can't be undone.

   Revisions 2 and 3 tried to judge omissions from the shape of the `batchGetStats` result (how many came back, how big the batch was). Each rule left a case where a deleted video never recorded a miss, and so settled `Missing` instead of `VideoVanished` and dropped out of the results. The confirm check removes that whole class: every omission is looked at again, one way, whatever the batch looked like. Whether `videos.list` is itself atomic is **Unverified**; the two-miss and 20-hour rules guard against a false omission there too. The cost is small, because the confirm check covers only omitted IDs.

   These rules apply to every `batchGetStats` read, tracking's daily reads and the sweep's reads of finished videos alike. After two counted misses the video is `Vanished`. Being seen again resets the count.

   A `Vanished` video is never read again and nothing raw is ever written for it. If an uploads page lists it again during its channel's window, `ReappearedAt` is set and counted in the status report, so the false-vanish rate is measured. It is not revived, because its raw data is gone and its outcome is written.

   **Enrolled channels get the same two-miss rule, through one routine.** Slice 2 marks a channel missing from `channels.list` vanished at once. That rested on `channels.list` being atomic, which is **Unverified**. In slice 3 a vanish deletes an enrolled channel's whole window of raw data, so every check of an enrolled channel, whether from the sweep or from tracking's not-found uploads check (point 6), goes through one `ChannelVanishRule` routine. It applies the two-miss and 20-hour rules with the count on `CohortChannelTracking` (`ConsecutiveMisses`, `LastMissAt`), and when the channel does vanish it writes outcomes for every unsettled video through `VideoSettler` in the same save (point 4). Candidate channels keep the slice 2 behaviour, so no slice 2 code changes for this.

9. **One bad item can't block 49 others.** Work is done in batches of 50 with one save per batch.
   - If a batch save fails, the step retries that batch one video at a time, so only the bad video is skipped.
   - If a batch **call** fails twice in a pass, the batch is split in half and retried, down to single videos.

   Slice 2 avoided the same trap with one save per channel.

10. **Each stored row is refreshed by its own clock, and only rows worth keeping are refreshed.** The sweep picks work per row, by that row's own `RefreshedAt`, not by one shared date. It looks only at enrolled channels that are not vanished, and at their videos that are not vanished:
    - videos whose `LastConfirmedAt` or metadata is older than 25 days get `batchGetStats`;
    - videos whose flags or text are older than 25 days get `videos.list`;
    - channels whose `LastConfirmedAt` or metadata is older than 25 days get `channels.list`.

    Candidate, deferred and rejected channels are never swept: their data is meant to expire on its 30-day clock, and sweeping them would spend Shared quota before enrolment runs. A non-vanished video with no flags row at all is tracking's job, retried on every pass, not 40 days later by the sweep.

11. **Lifecycle tests run in approved mode, on purpose.** Unapproved, a channel row lasts 29 days from first discovery. The observation window runs to about 76 days after enrolment. So with the default flags, a whole-window run deletes its own cohort partway through. That is correct: unapproved data must not outlive 30 days. Tests that follow a full window set `DerivedMetricsApproved = true` with a test approval reference. One test runs unapproved and checks that the cohort is deleted on time. A developer fixture run with the default flags will show tracking for at most about 29 days.

12. **"Likely Short" is a guess, and is called one.** YouTube Help says that since 15 October 2024 a Short is a vertical or square video up to 3 minutes long. The API gives duration but not shape, so `LikelyShort` means duration ≤ 180 seconds (configurable). Short landscape videos will be wrongly marked as Shorts. The raw duration is kept in metadata, so the cutoff can change. The only official Shorts signal is the YouTube Analytics `creatorContentType` dimension, which covers only channels you own, so the error rate can be measured only on the owner's own channels, in slice 8 (`policy-notes.md` section 5). Whether a human look in slice 4 may stand in is a slice 4 question. Confidence:
    - the 3-minute rule: Verified (YouTube Help);
    - `creatorContentType` exists: Verified (Google's Analytics API documentation);
    - how accurate the guess is: Unknown.

13. **View-count epochs are data, not code.** YouTube changed how views are counted on 2025-03-31 (Shorts replays), 2026-08-27 (views from the first frame) and 2026-11-16 (co-viewing); see `policy-notes.md` section 4. They go in configuration as `Tracking:ViewCountEpochs`, each meaning 00:00 UTC on that date. YouTube gives dates, not times, so a window that touches a boundary day is flagged as crossing it. A new change needs one config line and no code.

14. **Batch stats has a per-minute limit as well as a daily one.** Google allows 600 batch-stats calls a minute.
    - The meter gets a per-minute pacer for that bucket, driven by `TimeProvider`.
    - The pacer waits **before** the quota guard is entered, never inside its lock, so pacing never blocks other buckets.
    - Tests advance the fake clock rather than wait.

    At about 600 calls a day the pacer won't trigger, but a live burst must not trip the limit.

## 3.1 What changes, by layer

**Domain:**
- the seven entities above;
- enums `VideoTrackingStatus` (`Tracking = 0`, `Finished = 1`, `Vanished = 2`) and `ReadingStatus` (`OnTime = 0`, `Late = 1`, `Missing = 2`, `VideoVanished = 3`).

Outcome rows exist only once settled, so there is no `Pending` value.

`CohortVideo` columns:
- `VideoId` (unique, max 64), `CohortChannelId` (FK, cascade);
- `FirstSeenAt`, `SettleBy`, `Status`;
- `ConsecutiveMisses`, `LastMissAt`, `ReappearedAt`, `LastConfirmedAt`;
- `LikelyShort` (nullable), `Source`.

`CohortVideoOutcome` has PK `CohortVideoId` and `SettledAt`, the day-14 status, age and flags, and the day-7 status, age and nullable flags (point 5). `CohortChannelTracking` has PK `CohortChannelId`, `StartedAt`, uploads checks succeeded and failed, `LastSuccessfulCheckAt`, `WindowClosedAt`, and the channel's `ConsecutiveMisses` and `LastMissAt` (point 8). Every table with a video or channel ID gets the slice 1 `FIXTURE_` check constraint.

**Persistence:**
- `DbSet`s, configurations, one migration, and its idempotent script `scripts/migrate-add-format-predictor-tracking.sql`;
- indexes: unique `(CohortVideoId, CapturedOn)` on snapshots, and `Status`, `SettleBy` and `LastConfirmedAt` on `CohortVideo`.

**Retention:**
- all seven tables registered (the coverage test enforces it);
- video-snapshot deletes by their own clock, by an unconfirmed parent (approved), and at once for a vanished video or vanished channel;
- the same vanished-video and vanished-channel deletes for video metadata, flags and text;
- metadata, flags and text clocks;
- derived deletes, children before key rows;
- the slice 1 downgrade guard unchanged.

**Options** (`FormatPredictorTrackingOptions`, new `Tracking` block, validated on start):

| Option | Default | Rule |
| --- | --- | --- |
| `ObservationDays` | 60 | Videos published from `EnrolledAt` up to this many days later are tracked |
| `UploadsGraceDays` | 2 | Uploads are checked until `ObservationDays` plus this, so a day-59 video found a day late still counts |
| `EarlyReadingDay` | 7 | Day-7 flags |
| `ReadingDay` | 14 | Day-14 result |
| `LateToleranceDays` | 2 | Readings up to `ReadingDay` (or `EarlyReadingDay`) plus this still count |
| `LikelyShortMaxSeconds` | 180 | |
| `VanishAfterMisses` | 2 | |
| `MinHoursBetweenMisses` | 20 | |
| `ExistenceRecheckDays` | 25 | Below `Retention.ConfirmationDays` minus the safety margin |
| `ViewCountEpochs` | 2025-03-31, 2026-08-27, 2026-11-16 | Sorted, distinct |
| `Levels` | 1,000; 10,000; 100,000 | Ascending, exactly three |

`Quota.BatchGetStatsPerMinute` (default 600) is added to the quota block.

**Data seam** (`IPublicChannelDataSource`, two new methods):
- `GetVideoStatsAsync(ids)`: up to 50 IDs, returns `VideoStats(VideoId, PublishedAt, DurationSeconds, Views, Likes?, Comments?)`, omitted IDs absent, one BatchGetStats call;
- `GetVideoDetailsAsync(ids)`: up to 50 IDs, returns `VideoDetails(VideoId, Title, MadeForKids, CategoryId)`, one Shared unit.

Gate, meter (with pacer) and fixture all implement both methods. The slice 1 gate test reflects over every interface method, so it covers both with no edit (Verified: `ApprovalGateTests.cs`).

**Synthetic world:**
- `SyntheticVideo` gains:
  - a duration;
  - made-for-kids and category;
  - a title;
  - an optional vanish time;
  - a growth curve: views at age *a* = final × (1 − e^(−a/τ)).
- `WithScaledViews` scales `final` only.
- The generator currently squeezes every upload to the world's anchor time, so no future uploads exist (Verified: `SyntheticChannelGenerator.cs`). It gains an option to schedule uploads after the anchor, so tests can watch videos appear across passes.
- All new traits draw from a **new, separate** seeded random stream, and the existing draw order is untouched. So every slice 2 world, and every slice 2 test, stays byte-for-byte the same.

**Application** (pure, in `Features/FormatPredictor/Tracking/`):
- `DayReading.Resolve` handles both day 7 and day 14 through one rule, parameterised by day. It takes the publish time, ordered readings, the settle-by time and now, and returns the status, the chosen reading and its age.
- `ViewCountEpoch.Classify`.
- `LikelyShortRule`.
- `TrackingThresholds`, the plain mirror of the options. It follows the slice 2 seam pattern, so Application never references Infrastructure.

**Infrastructure:**
- `TrackingPlanner`: pure ordering. Videos closest to a deadline come first, whether it is their day-7 or their day-14 deadline, then other tracked videos by age, then uploads checks oldest-checked first, then missing details.
- `TrackingStep : ICollectorStep`:
  - **stats work (BatchGetStats):** read stats in urgency order, skipping videos that already have today's snapshot (checked before the call, as `EnrolmentEvaluator` does). Write snapshots and metadata, set `LikelyShort`, recompute `SettleBy` on the first stats response, queue omitted IDs for the confirm check, and settle outcomes through `VideoSettler`.
  - **Shared work:**
    1. run the uploads check for each in-window channel, which updates its coverage record;
    2. register new in-window videos;
    3. a video already past settle-by when found is created and settled `Missing` at once;
    4. fetch details for non-vanished videos with no flags row;
    5. run the confirm check (`videos.list`) on IDs the stats reads omitted, and count misses (point 8);
    6. run a `channels.list` check, through `ChannelVanishRule`, for any channel whose uploads check came back not-found (point 6).
  - One save per batch, with the per-video and split fallbacks of point 9. A stop in one bucket ends only that bucket's work.
- `ExistenceSweepStep : ICollectorStep`: per point 10, with the same save, fallback and per-bucket stop rules.
- `VideoSettler`: builds the outcome row (day-14 and day-7 results) for every settle and vanish path, in the caller's save (point 4). The caller passes the full reading list, stored readings plus any added in the current unsaved batch, because a database query would not see rows added but not yet saved (High confidence, from how EF Core queries work; a test proves it).
- `ChannelVanishRule`: the one routine for checking an enrolled channel's existence (point 8).
- `PerMinutePacer`.
- DI order: `DiscoveryStep`, `TrackingStep`, `ExistenceSweepStep`, `EnrolmentEvaluator`.

**Slice 2 files changed:**
- `EnrolmentEvaluator`, `DiscoveryStep` and `GetFormatPredictorStatus` count `EnrolledAt != null` (point 3);
- the `ICollectorStep` doc comment gets the new order;
- `CollectorDependencyTests`: the expected set gains the two new steps, and the step count becomes 4;
- `FormatPredictorArchitectureTests.SharedSeamTypes` gains `VideoStats`, `VideoDetails` and `FormatPredictorTrackingOptions`.

**Status endpoint** (same endpoint, wider DTO):
- videos tracked, finished, vanished and reappeared;
- outcomes by status;
- channels whose uploads checks failed more than half the time;
- publish-time mismatches;
- the existence backlog per row type (items past 25 days);
- today's use per bucket;
- enrolled channels that later vanished.

## 3.2 A video's life, step by step

1. **Seen.**
   - The newest-uploads page of an enrolled channel lists a video published at or after `EnrolledAt` and before `EnrolledAt + ObservationDays`.
   - A `CohortVideo` is created as `Tracking`, with `SettleBy`.
   - Videos published before enrolment are never tracked.
2. **Read daily.** It gets at most one snapshot per quota day until its day-14 result settles. A second pass on the same quota day adds no snapshot and changes none.
3. **Day 7.** Nothing is written at day 7. The day-7 result is computed from the stored snapshots when the outcome row is written, so one row is written once and a restart loses nothing.
4. **Settled.** Once a reading exists at 14 days or older, or `SettleBy` passes, the outcome row is written and the video becomes `Finished`.
5. **Kept alive.** A finished video gets no daily readings. The sweep refreshes it every 25 days for as long as its data is kept.
6. **Vanished.** Two counted misses (point 8), or its channel vanishing, mark it `Vanished`.
   - Before settling, its `VideoVanished` outcome, with whatever day-7 result the snapshots support, is written in the same save as the vanish.
   - The next hourly retention run deletes all its raw rows.
   - The outcome row stays.

A channel's uploads are checked from `EnrolledAt` until `EnrolledAt + ObservationDays + UploadsGraceDays`. Its last video settles by about 16 days after that. Then only the sweep touches the channel, and its coverage record is closed.

## 3.3 Failure isolation: what "doesn't corrupt other rows" means

Each of these has its own test, with the clock's time-of-day offset pinned in the test:
- **One missed day.** A video due that day settles late with its real age. Other videos are unaffected.
- **Two missed days.** A video due on the first missed day settles missing, with no reading, and is counted. A video due on the second settles late. Others are unaffected.
- **A failed channel.** If the uploads check for one channel throws, its coverage record counts a failure, and its new videos are found the next day. Every other channel is written normally.
- **A failed save.** That batch is retried per video. Only the bad video is skipped. The others in the batch and all other batches are written.
- **A repeatedly failing call.** The batch is split until the bad ID is isolated.
- **A partial batch.** Returned rows are written. Omitted videos get no snapshot and go to the confirm check; only those the confirm check also omits get a miss. A second miss under 20 hours later, or on the same quota day, is not counted. A deleted video records its misses whatever the size or shape of the batch it was in.
- **A quota or rate stop.** It stops only that bucket's work. Nothing is half-written. Urgent readings were first.
- **A restart mid-day.** No duplicate snapshots, no changed outcomes, no double misses.

## 3.4 Files

**New, Domain:**
- the seven entities in `Entities/FormatPredictor/`;
- `VideoTrackingStatus` and `ReadingStatus` in `Enums/`.

**New, Application:**
- `Features/FormatPredictor/Tracking/`: `DayReading`, `ReadingResult`, `ViewCountEpoch`, `LikelyShortRule`, `TrackingThresholds`;
- `VideoStats` and `VideoDetails` added to `PublicChannelRecords.cs`.

**New, Infrastructure:**
- `FormatPredictorTrackingOptions`;
- seven configurations, the migration and the SQL script;
- in `Services/FormatPredictor/`: `TrackingPlanner`, `TrackingStep`, `ExistenceSweepStep`, `VideoSettler`, `ChannelVanishRule`, `PerMinutePacer`.

**Changed:**
- the seam interface, the gate, the meter, the fixture source, `SyntheticVideo`, `SyntheticWorld`, `SyntheticWorldSpec`, `SyntheticChannelGenerator`;
- `RetentionRegistry`, `RetentionSweeper`;
- the options and validator, DI;
- `appsettings.json` (one new block, defaults only);
- `IAppDbContext.cs`, `ApplicationDbContext.cs`;
- the slice 2 files in 3.1;
- the status query and DTOs.

Publishing, OAuth and existing analytics are not touched.

## 3.5 Tests that carry the slice

The section files will list every test. The done-when rests on these:
- `Tracking_OneMissedDay_SettlesLate_OthersUnaffected`
- `Tracking_TwoMissedDays_SettlesMissing_Counted`
- `Tracking_FailedChannel_CoverageCountsIt_OthersWritten_CaughtUpNextDay`
- `Tracking_SaveFailsForOneVideo_OnlyThatVideoSkipped`
- `Tracking_CallFailsRepeatedly_BatchSplit_BadIdIsolated`
- `Tracking_PartialBatch_MissRules`: an omission confirmed by `videos.list` is one miss; an omission `videos.list` returns is no miss; same-day second miss ignored; under-20-hours ignored; second miss vanishes; 11 deleted videos in a 12-ID batch all record misses
- `Tracking_VanishedVideoSeenAgain_RecordsReappearance_NotRevived`
- `Collector_StepOrder_IsDiscoveryTrackingSweepEnrolment`
- `Tracking_BatchStatsStarved_UrgentReadingsDoneFirst`
- `Collector_SharedStarved_UploadsAndSweepBeforeEnrolment`
- `Enrolment_VanishedEnrolledChannel_FreesNoSlot`
- `Enrolment_TwoWorldsDifferingOnlyInViews_IdenticalDecisions_DifferentReadings`
- `DiscoveryAndEnrolment_NeverCallVideoMethods`
- `DayReading_Resolve_*`: table-driven on the pure rule, covering exactly 14 days, 14 days plus an offset, 15, 16, a hair past 16, no reading, vanished before 14, the daylight-saving day, a video found after its settle-by time, a `SettleBy` recomputed from a later stats publish time, and the day-7 rule (on time, late, missing, vanished before day 7)
- `ExistenceSweep_KeepsApprovedStatisticsAlive_StopsWhenSweepStops`
- `ExistenceSweep_RefreshesEachRowByItsOwnClock`
- `Retention_VanishedVideoOrChannel_AllRawRowsGoNextRun_OutcomeStays`
- `Vanish_OutcomeSavedWithVanish_RetentionBetweenPassesLosesNoDay7Result`
- `Tracking_RestartBetweenPasses_Day7ResultStillWritten`
- `Tracking_SettlingReadingAndOutcomeInOneSave_OutcomeOnTime`
- `Tracking_UploadsNotFound_ChannelOmittedTwice_VanishesWithOutcomes`
- `Tracking_UploadsNotFound_NoCoverageFailure_ChannelCheckQueued`
- `ExistenceSweep_EnrolledChannelOmittedOnce_NotVanished_TwiceVanished`
- `ExistenceSweep_SkipsCandidatesAndVanishedRows`
- `Tracking_Unapproved_CohortDeletedOnTime`
- retention coverage and per-table clocks for the seven tables
- `SyntheticWorld_Slice2WorldsUnchanged`: a fixed seed's slice 2 world is identical before and after the generator change

## 3.6 Risks, named up front

1. **The guess "under 3 minutes means Short" is wrong for short landscape videos.** It can be measured only on the owner's own channels (slice 8).
2. **A late reading slightly overstates views**, because views only grow. The real age is stored, and slice 5 reports late counts.
3. **The pattern of partial batch results is unknown** until slice 6. The miss rules are settings.
4. **Quota at full scale is unproven** until slice 6. Planning estimates at 2,000 channels and about 30,000 stored videos:
   - batch stats: about 600 calls a day for tracking, plus about 20 a day for the sweep;
   - Shared: up to about 2,000 units a day for uploads checks (to day 62), about 20–60 for new-video details, and about 25 for sweep refreshes.

   Slice 0 estimated the sweep at 1,200 batch calls a month; this plan needs about 600. These are estimates, not measurements.
5. **Titles are the first Text-class data.** If the audit restricts titles, `CohortVideoText` can be dropped without touching other tables.
6. **Model A loses made-for-kids and category for vanished videos** (point 5). The audit rules don't let us keep YouTube metadata past a vanish.
7. **Pull request 65 (slices 0 to 2) was still open** when this plan was written (Verified twice). Slice 3 code must not start until it is merged into `v2-rebuild`.

## Notes for later slices

- **Slice 4:** label from `CohortVideoText` and `CohortVideoFlags` while they are fresh. Decide whether a human Shorts check is allowed on other people's videos.
- **Slice 5:**
  - the median per Q10;
  - rates split by epoch, by likely-Short (with an unknown bucket) and by on-time versus late;
  - missing results shown in every denominator;
  - channels with poor coverage excluded or flagged.
- **Slice 6:** the live client maps `VideosResource.BatchGetStats` (`VideoStatsSnippet.PublishTime`, `VideoStatsContentDetails.Duration` as a protobuf duration, `VideoStatsStatistics`). It is present in the pinned SDK 1.75.0.4207 (Verified from the package's own documentation). Measure partial-batch rates and tune the miss rules.
- **Slice 7:** model B uses day-7 flags for every video and raw readings for surviving ones. Model A treats made-for-kids as unknown for vanished videos.
- **Slice 8:** measure the likely-Short error rate on the owner's channels with `creatorContentType`.
