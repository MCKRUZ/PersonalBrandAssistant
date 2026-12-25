# Format Predictor: implementation plan, slice 7 (Models A and B)

Revision 4, 2026-12-24. Draft for the owner's review. Revisions 2, 3 and 4 fold in review rounds 1, 2 and 3; `claude-integration-notes-slice-7.md` lists each finding and what changed. Round 3 was the last allowed and still found important problems, mostly in the repeat-freeze and scoring design. Revision 4 removes repeat freezes and fixes the scoring moment in advance. Revision 4 itself has not been reviewed.

This plan extends `claude-plan.md` (slices 0 to 2) and the plans for slices 3 to 6. Their rules still hold:
- official API only, no scraping;
- both flags off by default;
- every rate shows its denominator and range;
- nothing collected from other channels, and no model fitted on it, is committed to this public repository.

**Stacking.** Pull requests #65 to #69 (slices 0 to 6) are open. The branch `format-predictor/slice-7` starts from slice 6's head (b6652d3) and is rebased onto `v2-rebuild` once they merge.

## What slice 7 delivers

The handoff's row: "Models A and B, with the test above. Done when the result is reported even if the model loses."

The handoff's section 6, in its own words where it matters:
- **Model A, "should I start this?":** adds features known before posting to B1 (format, length, posting pace, story type, made-for-kids). It must not use any view counts.
- **Model B, "should I keep going?":** adds the first 7 days of views. Kept separate from Model A.
- **The test:** train on channels enrolled earlier and test on channels enrolled later, never both. Compare Brier score and calibration against B1. "Model A ships only if it beats B1 and the 95% bootstrap range of the improvement excludes zero. If it does not, ship B1 and say so."
- "Save every prediction with a timestamp and model version before the outcome is known. Never edit it afterwards."

Like slice 6, it has two parts:

| Part | What | Needs |
| --- | --- | --- |
| **A. Build** | Feature records fixed at each channel's prediction moment, the models, frozen versions, saved predictions, stored verdicts, and a Models section on the results page. Proved on synthetic worlds whose answer is planted. | Plan approval |
| **B. The real verdict** | The same code on live channels until the freeze is scored. No new code. | YouTube's approval, `DerivedMetricsApproved`, live labelling (Q29), the 85% hand check (Q30) and enough finished channels (section 7) |

**What Part A can't show.** Whether Model A or Model B works on YouTube. Synthetic worlds prove the code finds a planted effect and finds none when there is none. They say nothing about real channels.

**When Part B can answer.** The models freeze once 600 channels have a finished result; a result is due 78 days after enrolment (slice 5). Test enrolment then stays open until every format's slots are full or 280 days have passed, and the verdict comes 85 days after it closes: 78 for the last results to fall due and 7 of grace. That is at most a year after the freeze. With the 2,000-channel cohort that is up to 1,400 test channels. How long that takes depends on how fast discovery fills formats, which only slice 6's live week measures; it is many months at best. Without `DerivedMetricsApproved`, a channel is deleted 29 days after it is found, so nothing ever finishes and nothing freezes. The page says so.

**Deploy before the cohort starts.** A channel can train or test a model only if its feature record was written at its prediction moment (section 3). Channels enrolled before slice 7 runs never get one, so slice 7 should be live before Part B of slice 6 enrols anyone.

## 1. Rules for this slice

The policy pages were re-read for slice 6 on 2026-12-23; slice 7 makes no YouTube calls, so they were not re-read. The points that bind the models:

| Rule | Source | Effect on slice 7 |
| --- | --- | --- |
| Stored YouTube metadata (duration, made-for-kids, category, text) is deleted or refreshed within 30 days, approval or not, and deleted when its video vanishes | `policy-notes.md` 1 and 2.2; `RetentionSweeper` | A model can't learn from these fields for vanished videos. Copying them into our rows would keep them past their clock. |
| Our derived figures may be kept up to 36 months once approved | Derived-metrics policy | Feature records, predictions, fitted models and verdicts are derived metrics on the derived clock: 29 days without approval, 36 months with it. |
| Our numbers must be visibly ours | Derived-metrics policy, `policy-notes.md` 2.4 | Every model figure carries `source: "ours"` and the page's "ours, not YouTube's" label. |
| No model file built from collected data in the public repo | Handoff section 8 | Fitted models live only in the database (section 4). The repo holds code and synthetic fixtures only. |
| Channels that stop posting or disappear count as outcomes | Handoff section 5 | Every enrolled channel gets a feature record and a prediction, vanished or not (3.1). |
| Never compare across a view-count change | Handoff section 5, `policy-notes.md` 4 | A freeze trains and scores within one view-count epoch (5.4). |

## 2. Owner decisions

All proposals, with defaults. The owner can accept them all or change any.

- **Q32. Made-for-kids and category are left out.** The handoff names made-for-kids as an example feature. It is YouTube metadata: deleted 29 days after its last refresh and at once when the video vanishes (`RetentionSweeper`). A vanishing video is mostly a failing one, so "unknown" would teach the model that unknown means failure: a leak. Keeping our own copy would break the 30-day rule. Keeping it only for videos that never vanish trains on survivors. So the default leaves both out, and the page says so.
- **Q33. A channel's content is read from its early videos, up to day 21.** *This departs from "known before posting".* Model A asks "should I start this?", so its features should describe the plan: format, Shorts or long, story type, pace. The study can't see a channel's plan, only what it posts, and every tracked video is posted after enrolment (`TrackingStep.Uploads`: only videos in the 60-day window are registered). The default reads the Shorts share and story types from at most 3 window videos published in the first 21 days. A channel that does well may change what it posts; reading early limits that, but a slow poster may pick its second video after seeing its first one's views. The alternative, all window videos, is more data and a stronger leak.
- **Q34. Posting pace comes from before enrolment.** Pace after enrolment is driven by the outcome (slice 5 finding D7). Model A uses `UploadsPerWeekAtEnrolment`, `UploadsSeenAtEnrolment` and `AgeAtEnrolmentDays`, all fixed at enrolment.
- **Q35. A model must also beat its own method without the new features.** In this plan's prototype (section 7), a penalised logistic model on format alone (A0) beats B1 in 19 to 26% of runs in a world where nothing matters, because it pulls the formats toward the overall rate harder than B1 does. That is a real Brier gain, but it isn't the features. So Model A ships only if it beats B1 **and** beats A0, each with the range above zero. *This adds one condition to the spec's rule; it doesn't weaken it.*
- **Q36. Model B's ship rule.** The spec gives none. The default mirrors Q35: Model B ships only if it beats Model A on the same channels and beats the model then used for "should I start this?" (A if it shipped, otherwise B1), each with the range above zero.
- **Q37. Sizes and the scoring point are fixed in advance** (section 7, 5.3). Freeze at 600 finished training channels. Test enrolment closes when every format's slots are full at the slot count in force at the freeze, or 280 days after the freeze, whichever comes first; scoring happens 85 days after that close. Fewer than 400 scored channels is "not enough data". With the 2,000-channel cohort, that tests on up to 1,400 channels, fewer after missing results. Splitting the same 2,000 as 600 to train and 1,400 to test finds a real effect more often than 1,000 and 1,000: at the 99% range (Q40), 41% against 32% of the time for a moderate effect, 86% against 75% for a strong one (section 7, about 2 points of noise each). The alternative, 1,000 and 1,000, trains a better model but tests it on fewer channels, and finds less.
- **Q38. One freeze, one verdict.** The handoff asks for one test, and the 600 + 1,400 split uses the whole planned cohort, so a second freeze would have no new channels. There is one freeze per data source. If the verdict is "not enough data" or "B1 stays", B1 stays in use; testing again needs more slots, more months and a new plan, which is the owner's decision. Revision 3 allowed up to three freezes with stricter ranges; review round 3 found that design kept breaking (when to refreeze, which model is in use after a later verdict, how the error budget holds), so it is gone.
- **Q39. A0 doesn't replace B1.** If A0 beats B1 but A doesn't beat A0, the page reports it and B1 stays the "should I start this?" model. The alternative is to use A0: slightly better odds, but a model the spec didn't ask for, won on how it pools formats.
- **Q40. The ship range is 99%, not the spec's 95%.** *This makes the spec's rule stricter.* In the prototype (section 7), with nothing real to find and the planned 600/1,400 split, Q35's rule at a 95% range still ships Model A 4.4% of the time, against the 2.5% such a range should allow; the prototype shows the range comes out too narrow here but not why. At a 99% range (0.5% in each tail) it ships 1.9% of the time. The price: a moderate real effect is found 41% of the time instead of 60%, a strong one 86% instead of 93%. The level was chosen by a rule written down while the run was going, before any result was seen: the least strict level that brings no-effect false wins to 2.5% or below. Q36's comparisons for Model B use the same level.
- **Q41. The label gate is 80%.** The freeze waits until at least 80% of the training channels that posted early have at least one story-type label from a labeller version that passed its hand check. Below that, story type would be mostly averages. The alternative, a lower bar, freezes sooner on a weaker story-type feature.
- **Q11 (open since slice 3). The day-7 tolerance.** Built with the default: on time from 7 to 8 days, late from 8 to 9, missing past 9. Model B is its first user, so it needs the owner's yes now. Model B counts a late day-7 reading as known, as day 14 does.

## 3. What each model may see

### 3.1 The prediction moment and the feature record

Each model predicts for a channel at a fixed moment after enrolment, its **as-of time**: day 21 for Model A, day 30 for Model B. A video published by day 21 has its day-7 reading settled by day 30, the latest Q11's tolerance allows.

**A feature record is written for every enrolled channel when its as-of time passes**, whatever its status. A channel that vanished before then still gets one, from what we keep; spec section 5 counts it as an outcome. The record is the only thing training and prediction ever read, so a feature can't change after its as-of time.

- The record waits 7 days for its early videos' labels and reads only labels written by the end of that wait (`LabelledAt`). The same wait applies to every channel. A record written later, after an outage, reads by the same cut-off, so it comes out the same, and it is marked late.
- It stores each value as read, **with missing values left missing**, and the labeller version of each label. Filling the gaps needs training averages, which exist only once the models freeze, so the freeze does it (3.2).
- `ModellingStep` (5.1) writes records each day. It reads only channel facts fixed at enrolment, videos published by the as-of time, day-7 rows due by then, and labels written by the end of the wait.

### 3.2 Features

| Feature | Model | Read from, at the as-of time | For a channel that vanished | Why it is allowed |
| --- | --- | --- | --- | --- |
| Search format | B1, A0, A, B | `CohortChannel.StratumFormatId` | Kept | B1's own grouping (Q16) |
| Pace at enrolment (uploads a week) | A, B | `CohortChannel.UploadsPerWeekAtEnrolment` | Kept | Counted before enrolment (Q34), so not driven by the outcome. Discovery finds channels through a video search, so an enrolled channel is expected to have at least one upload; one with none (rare: its videos went private before enrolment) gets pace 0. `EnrolmentRules.UploadsPerWeek` spreads uploads over at least 2 weeks. |
| Uploads seen at enrolment | A, B | `CohortChannel.UploadsSeenAtEnrolment` | Kept | Fixed at enrolment |
| Channel age at enrolment | A, B | `CohortChannel.AgeAtEnrolmentDays` | Kept | Fixed at enrolment |
| Shorts share of early videos | A, B | `CohortVideo.LikelyShort` of at most 3 window videos published by day 21. Publish time comes from `VideoSettler.PublishBasis`, worked out from `SettleBy` and the settings in force when the snapshot is written; it outlives the metadata. The snapshot stores which videos were counted, not their publish times, so a later settings change can't change the record. | Kept | Derived from duration (Q33) |
| Story-type mix of early videos | A, B | `VideoLabel.StoryType` of the same videos, labelled by the end of the 7-day wait, with its labeller version | Videos that vanished before labelling have no label | Our label; needs Q29 and Q30. Only labels from the labeller versions the freeze accepted are used; any other label is treated as missing (5.1). |
| Early videos reaching 1,000 and 10,000 views at day 7 | B | `CohortVideoOutcome` day-7 `ReachedLevel1` and `ReachedLevel2` of the same videos, rows whose deadline (`DueAt`) is by the as-of time | Kept; written as missing if never read | Our derived flag; no view count is stored or read |

**Left out:** made-for-kids and category (Q32); subscribers at enrolment, a YouTube statistic deleted when the channel vanishes, so it trains on survivors; any count of videos posted after enrolment (Q34); day-14 readings, which are part of the outcome.

**No missing-value flags on early content.** At the freeze, a channel with no early video, or no usable label, gets its format's average over that freeze's training channels for the Shorts share and the story-type mix, with no flag; a format with no training channel gets the average over all training channels. The averages are stored with the frozen version, so a prediction can be repeated exactly. A flag would let the model learn "posted nothing yet, so it fails", which tells the owner nothing about what to start. Model B's day-7 shares are imputed the same way. A video deleted before day 7 counts as not reaching the level, as at day 14 (slice 3, point 8); a reading missing for any other reason is left out of the share.

### 3.3 Model form

- **B1** is slice 5's estimator, refitted on the training channels only. Its prediction is the posterior mean rate of the channel's search format; a format with no training channel gets the overall rate. The results page's B1, fitted on all channels, is not used here.
- **A0, A and B** are logistic models with an L2 penalty, fitted by iteratively reweighted least squares on MathNet's linear algebra (already referenced; no new package). Format effects are penalised, so a small format is pulled toward the overall rate and a format with no training channel gets it.
- The penalty is picked from a fixed list by 5-fold cross-validation on the training channels, folded in enrolment order.
- Each model is fitted for each level (1,000, 10,000 and 100,000 views). **The ship decision uses 10,000 only**, the handoff's headline. A level with fewer than 20 training successes gets no model, and the page says "too few successes to fit".
- All fits use a fixed seed, so the same records always give the same model.
- A level with fewer than 20 training successes at 10,000 views blocks the freeze (5.1), since the ship decision needs that level.

**The training set is slice 5's as-counted view:** quitters count as failures (Q8); results that are missing, poorly watched or crossed a view-count change are left out, and counted. The only discovery order ever built is date order (slice 5), so no winner-biased channel exists to exclude. Fixture and live rows never mix: every new table carries `Source`, and a freeze reads only the configured source.

## 4. Stored rows

### 4.1 New tables

All are derived metrics and carry `Source`.

- **`ModelFeatureSnapshot`**: channel, model (A or B), as-of time, written at, whether it was written late, and the feature values as JSON: each counted early video's internal row ID, Shorts flag, story-type label with its labeller version, and day-7 flags, with missing values marked missing. Never a title, a YouTube metadata field or a view count.
- **`FormatModelFreeze`**: frozen at (the split time), the outcome settings in force (JSON plus a hash), the range level it must clear, the labeller versions it accepted, the list of formats and the slot count per format in force, and the scoring plan: the latest test close (`TestCloseBy`, freeze + 280 days) and the grace period (7 days). One row per source.
- **`FormatModelVersion`**: freeze, kind (`B1`, `A0`, `A`, `B`), level, training channels and successes, feature-set version, seed, penalty, the fitted figures, the imputation averages, and for A the section 6 plan table with its ranges, as JSON. They never leave the database.
- **`FormatPrediction`**: version, channel, the snapshot it used, `PredictedAt` (database clock, `now()`), probability.
- **`FormatModelVerdict`**: freeze, the moment test enrolment closed and why (slots full or `TestCloseBy`), scored at, the verdict for each model, Brier scores, gains and calibration with their ranges, the counts, and the outcome-settings hash used.
- **`FormatVerdictChannel`**: verdict, channel, the outcome it was scored with. The verdict's figures are stored too, so they survive a channel's deletion.

### 4.2 Never edited

- A Postgres trigger rejects every `UPDATE` on all six tables, and an EF `SaveChanges` check refuses a modified row before it reaches the database, with a clear error.
- Unique indexes: one snapshot per channel and model; one freeze per source; one prediction per version and channel; one verdict per freeze.
- **Saved before the outcome is known.** "Known" means the channel's result is due (enrolment + 78 days): a channel's result can't be settled before then (`ChannelOutcomeRule` keeps it running), although some of its videos' day-14 rows may be. No model reads those rows. A prediction is refused at or after the due time, and for a channel whose due time is at or before the freeze (a training channel). Tests try both. The page states this meaning of "before the outcome is known".
- Deletes are left to retention. They aren't blocked by a trigger, which would fight the cascades. No foreign key uses `ON DELETE SET NULL`, which would fire an update the trigger rejects. Tests run the cascades on Postgres, not an in-memory database.

### 4.3 Retention

All six join `RetentionRegistry` on the derived clock:
- snapshots, predictions and verdict channels cascade with their channel;
- a freeze is kept on `FrozenAt`, and its versions, predictions and verdict cascade with it;
- the sweeper deletes children before parents, and its existing failure log covers a step that fails.

Without approval nothing freezes, so these rules never act on live data. Logs never carry a per-channel prediction or a fitted figure.

## 5. The test

### 5.1 Freezing

`ModellingStep` runs after labelling in the collector pass. It makes no YouTube calls and has no quota cost. Its endings are `Finished`, `NothingToDo`, `Blocked`, `Misconfigured` and `Error`; none fails a quota day (Q26).

It freezes B1, A0, A and B at each level when all of these hold:
1. 600 channels have a training result at 10,000 views (3.3), each with an A and a B snapshot, all in the current view-count epoch, with at least 20 successes among them;
2. **enough training channels have a usable label** (Q30): of the training channels with at least one early video, at least 80% have at least one label from a labeller version that has passed its hand check (Q41). No usable label at all means blocked. A passed version is read from `LabellerVersionRecord.CheckGate`, which is kept after the check samples expire;
3. no freeze exists yet for this source (Q38).

**The accepted versions are fixed at the freeze.** The freeze row stores the set of labeller versions that had passed at that moment. Training and every later test prediction use only labels from that set; any other label, including one from a version created or passed after the freeze, is treated as missing and imputed. So a later change to `CheckGate` can't change a frozen model or its predictions, and a prediction can be repeated exactly. The page counts the labels left out.

Fixture rows are exempt from gate 2, as `LabelledViewBuilder` already does (the gate reads `NotOnRealData` for synthetic data); live rows never are.

If 1 holds and 2 doesn't, it ends `Blocked` and the page shows the share of training channels with a usable label against the 80% needed. Without labelling (Q29 no) the gate never opens, and slice 7 is re-planned, as Q29 says.

**The split is fixed by the freeze time T.** Training channels are those whose result was due by T. Test channels are those whose result is due after T and that meet 5.3's test conditions (enrolled by the close, in a frozen format, within its frozen slot count). No channel can be in both. Every test channel's records were written at its own as-of time, before or after T, and every prediction is saved before its result is due. The capped cohort doesn't starve the test: channels enrolled in the 78 days before T are all test channels.

**Format mix.** Each format has 50 slots, claimed for good (slice 5, Q23). Formats that fill fast land mostly in training and slow ones mostly in test. The page shows each format's training and test counts. The prototype draws formats evenly over time, so section 7's figures don't include this.

### 5.2 Predicting

At the freeze, and each day after, every frozen model saves one prediction for each test channel that has its snapshot. A test channel always reaches day 30 before day 78, so each one normally gets all four predictions.

### 5.3 Scoring, once

**Test enrolment closes** at the first moment every format has reached the slot count stored in the freeze row, or at `TestCloseBy` (freeze + 280 days), whichever comes first. Slots are claimed for good (slice 5, Q23), so "full" can't revert. The freeze row also stores the list of formats; a format added later is not part of this test and doesn't delay the close. **A test channel** is one whose result is due after the freeze, that enrolled by the close, in a frozen format, and among the first N to enrol in its format, where N is the frozen slot count. So raising the slot setting later adds channels to the study but never to this test.

**It scores once**, 85 days after the close: the last test channel's result falls due 78 days after it enrolled, and 7 more days let late readings arrive. A test channel whose result is still `Overdue` or running then counts as a missing result: left out of the headline and counted, and a failure in the worst case. Every input to this moment is fixed in the freeze row or in enrolment times, so no one picks it, and it is never later than a year after the freeze.

**The scored channels** are the test channels with a scored result under the freeze's own outcome settings and all four predictions saved. Later settings changes don't touch them. Fewer than 400 means "not enough data".

At scoring, the step writes the verdict and its channels, and never changes them:
- **Brier score** per model, with its 95% range;
- **paired gain** for each comparison in Q35 and Q36: per channel, the comparison model's squared error minus the candidate's, averaged, with its 99% range (Q40), stored in the freeze row;
- **ranges** come from 2,000 bootstrap resamples of channels with a fixed seed; resampling whole formats instead gave the same figures in the prototype (section 7);
- **calibration, against B1:** for each model, the mean predicted against the observed rate with a range, and 5 bins of equal channel count by predicted value, each with predicted, observed and n;
- **Shorts and long separately:** the same gains for channels whose early videos were mostly Shorts, mostly long, or unknown. Reported, never used to ship;
- **the worst case:** the gains with missing results counted as failures, shown beside the headline and never used to ship;
- the 1,000 and 100,000 levels, reported the same way and never used to ship.

**Three verdicts:**
1. **Model A ships:** both Q35 gains clear the freeze's range.
2. **B1 stays:** the freeze was scored and A didn't meet Q35. The page says "Model A did not beat B1. We use B1.", names the condition that failed, and says how often a test of this size misses a moderate effect (about 6 times in 10, section 7), so a loss isn't read as proof the features don't matter.
3. **Not enough data:** fewer than 400 scored channels. The page says how many there were and that B1 stays in use. Testing again needs more slots and a new plan, which is the owner's decision (Q38).

Model B gets the same three under Q36.

### 5.4 View-count changes

A freeze trains within one view-count epoch. Test channels whose result crosses a change are left out by the outcome rule and counted; test channels in a later epoch than the training channels are left out and counted too. If that leaves too few, the verdict is "not enough data", with the reason.

## 6. What the owner sees

A **Models** section on the results page, under the format table:
- **The freeze:** waiting for N more finished channels; blocked, and by which gate; frozen on a date, X of its test channels finished; or its verdict sentence. It shows the training and test counts per format.
- **For a scored freeze:** a table per level with model, channels, Brier score with range, each gain with its range, and calibration. The Shorts, long and worst-case splits sit under it. Every figure is marked as ours.
- **When Model A is in use:** the "should I start this?" table shows, for each format, A's chance of success for a brand-new channel posting long videos and for one posting Shorts. The row describes a channel as the cohort first sees one: 1 upload, age 0 and the pace `EnrolmentRules.UploadsPerWeek` gives for that (1 upload spread over 2 weeks, 0.5 a week), worked out by the same function rather than typed in. The model learned pace from before enrolment, so it can't say what a planned pace would do. Story types are weighted by the training channels' mix. The table shows how many training channels sit near that row (at most 3 uploads and at most 14 days old at enrolment), and says the figures are an extrapolation if fewer than 30 do. Each chance comes with a 90% range from 200 refits on resampled training channels, made at the freeze and stored with the version, and the format's training count. AI feasibility and work per video sit beside it, never blended in. Otherwise the page keeps slice 5's B1 table and says "B1 in use".
- The left-out features and why (Q32).

`GET /api/format-predictor/models` serves it (MediatR query, as slice 5's results).

A clickable mockup of the section, with sample data and labelled as a mockup, goes to the owner before the frontend is built, per the screens-first rule.

**Slice 8** saves predictions for the owner's own planned channel. It adds that subject to `FormatPrediction` then; slice 7's rows are all cohort channels.

## 7. Sizes, from the prototype

`planning/format-predictor/prototypes/model_a_prototype.py` simulates the test: 40 formats, an overall rate of 10%, channels in enrolment order, the earlier block trains and the later block is held out. Each table gives its runs per row. "Moderate": going from all long videos to all Shorts multiplies a channel's odds by about 5, one standard step of pace by about 1.6, and story types differ by about 1.6 times either way. "Strong": about 11, 2.2 and 2.2 times. Neither is measured: no one knows how much these features matter on YouTube.

**Revision 1's run** had full data: a continuous Shorts share, one known story type, a made-for-kids feature, no imputation; 60% train, 40% held out. It showed why Q35 is needed: when nothing matters, A beats B1 in 9 to 23% of runs, and A0, the same method on format alone, does too.

100 runs per row:

| World | Finished | A beats B1 | A0 beats B1 | A beats A0 | Both |
| --- | --- | --- | --- | --- | --- |
| No effect | 200 | 21% | 23% | 6% | 6% |
| No effect | 1,000 | 17% | 26% | 3% | 3% |
| No effect | 2,000 | 9% | 19% | 6% | 4% |
| Format only | 200 | 12% | 20% | 4% | 3% |
| Format only | 2,000 | 1% | 1% | 1% | 0% |
| Features matter, moderate | 1,000 | 60% | 7% | 62% | 57% |
| Features matter, strong | 1,000 | 89% | 7% | 88% | 88% |

**Revision 4's run** matches the plan: no made-for-kids; the Shorts share read from 0 to 3 early videos; story types relabelled at random 15% of the time (about 13% wrong, under the hand check's 15%); channels with no early video imputed; every channel has a pace, as nearly every enrolled channel has at least one upload; uploads seen and age as features with no effect; the overall rate held at 10% in every world; the penalty folded in enrolment order. 2,000 bootstrap resamples. "Ships" is Q35's rule, A beats B1 and A0, recorded at three range levels in the same runs.

| World | Train | Test | Runs | 95% range | 98% range | 99% range |
| --- | --- | --- | --- | --- | --- | --- |
| No effect | 600 | 1,400 | 2,000 | 4.4% | 2.9% | 1.9% |
| Format only | 600 | 1,400 | 600 | 0.2% | 0.2% | 0.2% |
| Features matter, moderate | 600 | 1,400 | 600 | 60% | 49% | 41% |
| Features matter, moderate | 1,000 | 1,000 | 600 | 53% | 42% | 32% |
| Features matter, strong | 600 | 1,400 | 600 | 93% | 90% | 86% |
| Features matter, strong | 1,000 | 1,000 | 600 | 87% | 80% | 75% |

Noise: about half a point on the no-effect row, about 2 points on the others.

What the runs show:
- **The spec's rule alone is fooled; Q35's mostly isn't.** With full data, A beats B1 in 9 to 23% of runs when nothing matters, and A0 does as often, so the win is how formats are pooled. Q35's rule cuts that to 4.4% at a 95% range, still above the 2.5% the range should allow, and Q40's 99% range brings it to 1.9%.
- **The test is weak for a moderate effect.** At the 99% range and the whole planned cohort (600 to train, 1,400 to test), a moderate real effect is found about 4 times in 10 and a strong one about 9 times in 10. Three early videos, label errors and imputation blur the features, and a 10% success rate leaves few successes to learn from.
- **Test channels matter more than training channels.** For the same 2,000, 600/1,400 beats 1,000/1,000 at every level. Hence Q37: train on 600 and test on every channel the cohort gives.
- **Resampling whole formats** instead of channels gave figures within 4 points of each other in every row of revision 2's run, so ranges resample channels.
- **Earlier runs are superseded.** Revision 2's run let the planted effects raise the overall rate to 13 to 15%, which overstated power. Revision 3's run gave 30% of channels no pace, far more than the cohort can have, and understated it (moderate 39% at a 95% range).
- **Model B was not simulated.** Early views likely predict the 14-day result strongly, so B probably needs fewer channels than A. That is a guess (**Low** confidence); the planted tests only prove that B's code finds a planted effect.
- **What the prototype leaves out:** formats filling at different speeds, so training and test differ in format mix (5.1); a test set smaller than 1,400 after missing results.

## 8. Proof on synthetic worlds

Slice 5's planted generator gains a Shorts lean, story types, pace at enrolment and day-7 flags, each with a known effect. All IDs are `FIXTURE_`. Each world runs on 20 fixed seeds, so no test passes on one lucky seed.

| World | Planted | Must, over 20 seeds |
| --- | --- | --- |
| Features matter, strong, 2,000 channels (planted stronger than section 7's strong world, so 20 seeds can show it) | Shorts lean, pace and story type change the odds | A ships in at least 16 |
| Format only | Only format changes the odds | A ships in at most 3 |
| No effect | Nothing changes the odds | A ships in at most 3 |
| Leak, silence | Failing channels post nothing early | A ships in at most 3. The same world with a hidden "posted nothing" flag ships in at least 16, which proves the test can see a leak and the imputation removes it. |
| Leak, vanishing | Failing channels' early videos vanish before labelling | A ships in at most 3 |
| Early views matter | Day-7 flags predict the result beyond A's features | B ships in at least 16 |
| Early views don't matter | Day-7 flags are noise | B ships in at most 3 |

They carry the `Slow` trait if they run over 2 minutes, as slice 5's did.

Other tests:
- A snapshot ignores rows written after its as-of time, and is written for a vanished channel.
- Every new row rejects an update; a prediction can't be saved at or after its due time, for a training channel, or twice.
- The split puts no channel in both sets, and channels enrolled just before the freeze are test channels.
- Test enrolment closes when the frozen slot count fills, or at `TestCloseBy`; raising the slot setting after the freeze neither adds test channels nor delays the close; a channel beyond its format's frozen slot count, or in a format added after the freeze, is not a test channel; scoring happens 85 days after the close, and an `Overdue` channel then counts as missing.
- The scored channels use the freeze's own settings; a later settings change leaves a stored verdict unchanged.
- A second freeze for the same source never happens.
- A gain whose 95% range clears zero but whose 99% range doesn't is not a ship (Q40).
- The freeze is blocked when fewer than 80% of the training channels that posted early have a usable label, and when there are no labels at all; a label from a version outside the freeze's accepted set is treated as missing, including one that passes after the freeze, and a test prediction is the same whenever it is made; fixture rows are exempt.
- A snapshot written late, after an outage, reads the same labels as one written on time.
- Each verdict produces its sentence, including "did not beat B1" and "not enough data, B1 stays in use".
- The owner table's row uses `EnrolmentRules.UploadsPerWeek`, and the page warns when fewer than 30 training channels sit near it.
- Fits are the same for the same records and seed; a level with too few successes gets no model.
- Retention deletes snapshots and predictions with their channel and a freeze's rows with it, on Postgres.

## 9. Files

- **Domain:** `ModelFeatureSnapshot`, `FormatModelFreeze`, `FormatModelVersion`, `FormatPrediction`, `FormatModelVerdict`, `FormatVerdictChannel`, `FormatModelKind`, `ModelVerdictKind`.
- **Application:** `Features/FormatPredictor/Models/` with `SnapshotWriter`, `PenalisedLogistic`, `ModelTrainer`, `FreezeRule`, `PredictionWriter`, `FreezeScorer`, `ShipRule`, `GetFormatPredictorModels` and its DTOs; `EnrolmentRules.UploadsPerWeek`, now private, made callable for the owner table's row.
- **Infrastructure:** `ModellingStep` and its registration; EF configurations; the update check; `RetentionRegistry` entries; migration `AddFormatPredictorModels` and `scripts/migrate-add-format-predictor-models.sql`, with the triggers.
- **Api:** the `/models` endpoint. **Web:** the Models section of the results page.
- **Planning:** the prototype in `planning/format-predictor/prototypes/`.

## 10. Risks

1. **The test may be too small to see a real effect.** Even with the whole planned cohort and the 99% range, a moderate real effect is found about 4 times in 10, a strong one about 9 times in 10 (section 7). A "B1 stays" verdict doesn't prove the features don't matter, and the page says so whenever A loses.
2. **Labelling may never run** (Q29). Then the freeze stays blocked and slice 7 is re-planned without story type.
3. **Ship rules stricter than the spec** (Q35, Q36, Q40). A false "Model A works" is less likely, a true one slower to show.
4. **Channels enrolled before slice 7 runs get their feature records late** (3.1, and 11 item 1), so slice 7 should be deployed first.
5. **Q33 departs from "known before posting".** A channel's early videos stand in for its plan; a slow poster's second video may follow its first one's views.
6. **Older code:** the new endpoint, like the others, has no sign-in or rate limit. The host is on the owner's private network.

## 11. As built: where the code departs from this plan

1. **Channels enrolled before the deploy do get records, marked late** (changes risk 4). A record written more than a day after its label wait ends carries a late flag, and the screen can count them. Deploying first is still better.
2. **Fixture freezes accept every labeller version.** Live freezes still need a version that passed the hand check, and zero usable labels blocks them.
3. **Two extra cut-offs** in the feature record: a day-7 reading counts only if it settled by the read-by time, and a video counts as vanished only if it vanished by the as-of time. Both stop a record from seeing something that happened after its as-of time.
4. **The modelling step's endings are Finished, NothingToDo, Blocked and NotApproved**, not "Misconfigured". The existing Misconfigured code stops the whole pass and logs "check the API key", which is wrong here.
5. **Each fitted model stores its channels per format**, so the screen's channel counts come from the fit itself.
6. **Planted worlds run on the pure core** (Freezer.Fit, PredictionWriter.Due, FreezeScorer.Score), not through slice 5's generator and the database. They are fast and need no Docker. The database path is proven separately: the modelling Postgres tests run the same world end to end on a real Postgres.
7. **The flagged-silence world uses a clean step** (0 uploads if silent, 3 otherwise). With a noisy upload count the flag was blurred and the world shipped 15 of 20, one short.
8. **View-count change dates are read live, not frozen.** Everything else stays frozen, but a change YouTube announces after the freeze must still split epochs (5.4), so the freeze loads with the current list.
9. **Two guards the plan didn't list:** startup refuses settings where Model B's record (as-of day plus label wait) lands on or after the day a result is due, and the modelling step refuses to predict if the code's feature set differs from the one the freeze was fitted with.
10. **An A0-versus-B1 gain is reported** (never a ship condition), so the page can say when the format-only model beat B1 (Q39). Model A's sentence says "beat B1 but not the format-only model" when that is what happened, instead of the plan's "did not beat B1".
11. **The Models section follows mockup layout C** (the owner's question first, evidence in closed drawers), placed under every slice 5 section as the mockup showed, not straight under the format table: an existing test pins the order of the page's first three sections. It loads on its own, so a failure there leaves the rest of the page standing.
12. **The page shows more than the mockup did,** as 5.3 and 6 ask: figures for every scored level with a level picker (the ship level first, the others marked "reported only"), calibration groups for every model rather than Model A alone, and every gain in the Shorts, long and worst-case splits. Range labels come from the data: the gain range from the freeze's tail, the Brier and observed ranges from the backend's display tail (95%), the days to scoring from the score date minus the close date.
13. **Two wording fixes found while building the screen:** the frozen sentence says "at the latest" while test enrolment is open, and a label share shows one decimal rounded down, so 79.6% never reads as the 80% bar it misses.

14. **A fresh review of the screen against 5.3 and 6 found four wording gaps, all fixed test-first:** slots were called test slots, though a format's slots count every channel enrolled in it, training ones included; the gains table's role column said B against B1 decides Model B even after Model A shipped (B is then judged against A only) and said comparisons decided a verdict that was "not enough data"; Model A was described as using only what is known before posting, though length and story type come from its first videos up to day 21 (Q33); Model B was said to be asked a week in from its first week of views, though it is asked at day 30 from whether its early videos reached each level by their day 7. Also fixed: a late scoring run shows its actual date beside the due date the rule fixed; the unknown-length split says it holds evenly split channels too; and before a model answers, the page no longer calls the format table "what to go by", since before live data it can be empty. Not fixed: between the scoring date and the run that scores, the frozen sentence still reads "Scoring on" a past date.

### Review findings recorded, not fixed

- A late feature record reads two video fields (the settle-by date and the likely-Short flag) as they are when it is written, not as they were at its as-of time. Neither carries the outcome.
- The early-video cut-off combines frozen tracking settings with a settle-by date computed under live ones; it shifts only if those tracking settings change after the freeze.
- Retention deletes a freeze with every derived row (29 days without approval, 36 months with it), after which a second freeze could happen. This matches every other derived row; live data needs approval anyway.
- Missing-result channels join the worst case without the epoch check scored channels get. The worst case is reported, never used to ship.
- A channel whose early videos are exactly half Shorts is shown under "Unknown" in the splits.
- Model B's records use day 30 and day 37 cut-offs against A's day 21 and day 28, so the B-versus-A gain also includes labels that arrived later.
- After a feature-set change, the modelling step keeps reporting an error until the last test result is due, even when every prediction was already saved. Scoring is not blocked. (Review round 3.)
- A verdict written before its figures stored the view-count change dates reads back with that list empty. No verdict exists yet.
