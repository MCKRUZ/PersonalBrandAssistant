# Format Predictor: implementation plan, slice 7 (Models A and B)

Revision 2, 2026-12-24. Draft for the owner's review. Revision 2 folds in review round 1; `claude-integration-notes-slice-7.md` lists each finding and what changed.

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
| **B. The real verdict** | The same code on live channels until a freeze is scored. No new code. | YouTube's approval, `DerivedMetricsApproved`, live labelling (Q29), the 85% hand check (Q30) and enough finished channels (section 7) |

**What Part A can't show.** Whether Model A or Model B works on YouTube. Synthetic worlds prove the code finds a planted effect and finds none when there is none. They say nothing about real channels.

**When Part B can answer.** The models freeze once 600 channels have a finished result; a result is due 78 days after enrolment (slice 5). The verdict waits until 1,400 more have finished, the rest of the planned 2,000, or a year after the freeze, whichever comes first. How long that takes depends on how fast discovery fills formats, which only slice 6's live week measures; it is many months at best. Without `DerivedMetricsApproved`, a channel is deleted 29 days after it is found, so nothing ever finishes and nothing freezes. The page says so.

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
- **Q37. Sizes and the scoring point are fixed in advance** (section 7). Freeze at 600 finished training channels. Score once 1,400 test channels have finished, the rest of the planned 2,000-channel cohort, or 365 days after the freeze, whichever comes first, provided at least 400 have finished. The test set matters more than the training set: with 600 to train, a moderate real effect is found 22% of the time with 400 test channels, 48% with 800 and 72% with 1,400. The alternative, scoring at 800, gives a verdict sooner with about half the chance of seeing a moderate effect.
- **Q38. Later freezes.** A freeze gets one verdict. After "not enough data", the next freeze happens by itself. After "Model A ships" or "B1 stays", a new freeze needs the owner's go-ahead (setting `FormatPredictor:Models:AllowNextFreeze`, default false). Each later scored freeze must clear a stricter range, so more tries don't buy a false win: the second scored freeze needs 97.5%, the third 98.3% (the 5% shared across the tries). Every verdict stays on the page.
- **Q39. A0 doesn't replace B1.** If A0 beats B1 but A doesn't beat A0, the page reports it and B1 stays the "should I start this?" model. The alternative is to use A0: slightly better odds, but a model the spec didn't ask for, won on how it pools formats.
- **Q11 (open since slice 3). The day-7 tolerance.** Built with the default: on time from 7 to 8 days, late from 8 to 9, missing past 9. Model B is its first user, so it needs the owner's yes now. Model B counts a late day-7 reading as known, as day 14 does.

## 3. What each model may see

### 3.1 The prediction moment and the feature record

Each model predicts for a channel at a fixed moment after enrolment, its **as-of time**: day 21 for Model A, day 30 for Model B. A video published by day 21 has its day-7 reading settled by day 30, the latest Q11's tolerance allows.

**A feature record is written for every enrolled channel when its as-of time passes**, whatever its status. A channel that vanished before then still gets one, from what we keep; spec section 5 counts it as an outcome. The record is the only thing training and prediction ever read, so a feature can't change after its as-of time.

- The record waits up to 7 days for its early videos' labels, then is written with what exists. The same wait applies to every channel, so training and test channels are imputed alike.
- It records the labeller version whose labels it read.
- `ModellingStep` (5.1) writes records each day. It reads only channel facts fixed at enrolment, videos published by the as-of time, and day-7 rows settled by then.

### 3.2 Features

| Feature | Model | Read from, at the as-of time | For a channel that vanished | Why it is allowed |
| --- | --- | --- | --- | --- |
| Search format | B1, A0, A, B | `CohortChannel.StratumFormatId` | Kept | B1's own grouping (Q16) |
| Pace at enrolment (uploads a week) | A, B | `CohortChannel.UploadsPerWeekAtEnrolment` | Kept | Counted before enrolment (Q34). A channel too new for a pace gets 0 and a "no history" flag. Both are fixed at enrolment, not driven by the outcome. |
| Uploads seen at enrolment | A, B | `CohortChannel.UploadsSeenAtEnrolment` | Kept | Fixed at enrolment |
| Channel age at enrolment | A, B | `CohortChannel.AgeAtEnrolmentDays` | Kept | Fixed at enrolment |
| Shorts share of early videos | A, B | `CohortVideo.LikelyShort` of at most 3 window videos published by day 21. Publish time is `EarlySettleBy` minus 9 days, which lives on `CohortVideo` and outlives the metadata. | Kept | Derived from duration (Q33) |
| Story-type mix of early videos | A, B | `VideoLabel.StoryType` of the same videos, at the recorded labeller version | Videos that vanished before labelling have no label | Our label; needs Q29 and Q30 |
| Early videos reaching 1,000 and 10,000 views at day 7 | B | `CohortVideoOutcome` day-7 `ReachedLevel1` and `ReachedLevel2` of the same videos | Kept; written as missing if never read | Our derived flag; no view count is stored or read |

**Left out:** made-for-kids and category (Q32); subscribers at enrolment, a YouTube statistic deleted when the channel vanishes, so it trains on survivors; any count of videos posted after enrolment (Q34); day-14 readings, which are part of the outcome.

**No missing-value flags on early content.** A channel with no early video, or no label, gets its format's training average for the Shorts share and the story-type mix, with no flag. A flag would let the model learn "posted nothing yet, so it fails", which tells the owner nothing about what to start. Model B's day-7 shares are imputed the same way. A video deleted before day 7 counts as not reaching the level, as at day 14 (slice 3, point 8); a reading missing for any other reason is left out of the share.

### 3.3 Model form

- **B1** is slice 5's estimator, refitted on the training channels only. Its prediction is the posterior mean rate of the channel's search format; a format with no training channel gets the overall rate. The results page's B1, fitted on all channels, is not used here.
- **A0, A and B** are logistic models with an L2 penalty, fitted by iteratively reweighted least squares on MathNet's linear algebra (already referenced; no new package). Format effects are penalised, so a small format is pulled toward the overall rate and a format with no training channel gets it.
- The penalty is picked from a fixed list by 5-fold cross-validation on the training channels, folded in enrolment order.
- Each model is fitted for each level (1,000, 10,000 and 100,000 views). **The ship decision uses 10,000 only**, the handoff's headline. A level with fewer than 20 training successes gets no model, and the page says "too few successes to fit".
- All fits use a fixed seed, so the same records always give the same model.

**The training set is slice 5's as-counted view:** quitters count as failures (Q8); results that are missing, poorly watched or crossed a view-count change are left out, and counted. The only discovery order ever built is date order (slice 5), so no winner-biased channel exists to exclude. Fixture and live rows never mix: every new table carries `Source`, and a freeze reads only the configured source.

## 4. Stored rows

### 4.1 New tables

All are derived metrics and carry `Source`.

- **`ModelFeatureSnapshot`**: channel, model (A or B), as-of time, written at, labeller version, the feature values as JSON, and which were imputed. Never a title, a YouTube metadata field or a view count.
- **`FormatModelFreeze`**: frozen at (the split time), its number, the outcome settings in force (JSON plus a hash), the range it must clear (Q38), and the scoring plan (`TestTarget`, `ScoreBy`).
- **`FormatModelVersion`**: freeze, kind (`B1`, `A0`, `A`, `B`), level, training channels and successes, feature-set version, seed, penalty, and the fitted figures as JSON. They never leave the database.
- **`FormatPrediction`**: version, channel, the snapshot it used, `PredictedAt` (database clock, `now()`), probability.
- **`FormatModelVerdict`**: freeze, scored at, the verdict for each model, Brier scores, gains and calibration with their ranges, the counts, and the outcome-settings hash used.
- **`FormatVerdictChannel`**: verdict, channel, the outcome it was scored with. The verdict's figures are stored too, so they survive a channel's deletion.

### 4.2 Never edited

- A Postgres trigger rejects every `UPDATE` on all six tables, and an EF `SaveChanges` check refuses a modified row before it reaches the database, with a clear error.
- Unique indexes: one snapshot per channel and model; one prediction per version and channel; one verdict per freeze.
- **Saved before the outcome is known.** A prediction is refused at or after its channel's result due time (enrolment + 78 days), and for a channel whose due time is at or before the freeze (a training channel). Tests try both.
- Deletes are left to retention. They aren't blocked by a trigger, which would fight the cascades. Tests run the cascades on Postgres, not an in-memory database.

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
1. 600 channels have a training result at 10,000 views (3.3), each with an A and a B snapshot, all in the current view-count epoch;
2. the latest real hand check for the current labeller version passed (Q30, `LabelCheckSample.Gate`);
3. no earlier freeze is waiting for its verdict, and Q38 allows a new one.

If 1 holds and 2 doesn't, it ends `Blocked` and the page says which gate is missing. Without labelling (Q29 no) the gate never opens, and slice 7 is re-planned, as Q29 says.

**The split is fixed by the freeze time T.** Training channels are those whose result was due by T. Test channels are those whose result is due after T. No channel can be in both. Every test channel's records were written at its own as-of time, before or after T, and every prediction is saved before its result is due. The capped cohort doesn't starve the test: channels enrolled in the 78 days before T are all test channels.

### 5.2 Predicting

At the freeze, and each day after, every frozen model saves one prediction for each test channel that has its snapshot. A test channel always reaches day 30 before day 78, so each one normally gets all four predictions.

### 5.3 Scoring, once

**The scored channels** are the first 1,400 test channels to have a scored result: a result under the freeze's own outcome settings, with all four predictions saved. Later settings changes don't touch it. If `ScoreBy` (freeze + 365 days) comes first, whatever has finished is scored, if there are at least 400.

At scoring, the step writes the verdict and its channels, and never changes them:
- **Brier score** per model, with its 95% range;
- **paired gain** for each comparison in Q35 and Q36: per channel, the comparison model's squared error minus the candidate's, averaged, with its range at the freeze's level (Q38);
- **ranges** come from 2,000 bootstrap resamples of channels with a fixed seed; resampling whole formats instead gave the same figures in the prototype (section 7);
- **calibration, against B1:** for each model, the mean predicted against the observed rate with a range, and 5 bins of equal channel count by predicted value, each with predicted, observed and n;
- **Shorts and long separately:** the same gains for channels whose early videos were mostly Shorts, mostly long, or unknown. Reported, never used to ship;
- **the worst case:** the gains with missing results counted as failures, shown beside the headline and never used to ship;
- the 1,000 and 100,000 levels, reported the same way and never used to ship.

**Three verdicts:**
1. **Model A ships:** both Q35 gains clear the freeze's range.
2. **B1 stays:** the freeze was scored and A didn't meet Q35. The page says "Model A did not beat B1. We use B1.", names the condition that failed, and says how often a test of this size misses a moderate effect (section 7), so a loss isn't read as proof the features don't matter.
3. **Not enough data:** fewer than 400 channels had a scored result by `ScoreBy`. The page says how many there were, that B1 stays in use, and that the next freeze will try again on new channels.

Model B gets the same three under Q36.

### 5.4 View-count changes

A freeze trains within one view-count epoch. Test channels whose result crosses a change are left out by the outcome rule and counted; test channels in a later epoch than the training channels are left out and counted too. If that leaves too few, the verdict is "not enough data", with the reason.

## 6. What the owner sees

A **Models** section on the results page, under the format table:
- **Every freeze, newest first:** waiting for N more finished channels; blocked, and by which gate; frozen on a date, X of 1,400 finished; or its verdict sentence.
- **For a scored freeze:** a table per level with model, channels, Brier score with range, each gain with its range, and calibration. The Shorts, long and worst-case splits sit under it. Every figure is marked as ours.
- **When Model A has shipped:** the "should I start this?" table shows, for each format, A's chance of success for a long-video plan and for a Shorts plan, at the owner's pace (setting `FormatPredictor:Models:OwnerUploadsPerWeek`, default 2) and averaged over story types. Each comes with a 90% range from 200 refits on resampled training channels, made at the freeze, and the format's training count. AI feasibility and work per video sit beside it, never blended in. Until then, the page keeps slice 5's B1 table and says "B1 in use".
- The left-out features and why (Q32).

`GET /api/format-predictor/models` serves it (MediatR query, as slice 5's results).

A clickable mockup of the section, with sample data and labelled as a mockup, goes to the owner before the frontend is built, per the screens-first rule.

**Slice 8** saves predictions for the owner's own planned channel. It adds that subject to `FormatPrediction` then; slice 7's rows are all cohort channels.

## 7. Sizes, from the prototype

`planning/format-predictor/prototypes/model_a_prototype.py` simulates the test: 40 formats, an overall rate of 10%, channels in enrolment order, the earlier block trains and the later block is held out. 100 runs per row. "Moderate": going from all long videos to all Shorts multiplies a channel's odds by about 5, one standard step of pace by about 1.6, and story types differ by about 1.6 times either way. "Strong": about 11, 2.2 and 2.2 times. Neither is measured: no one knows how much these features matter on YouTube.

**Revision 1's run** had full data: a continuous Shorts share, one known story type, a made-for-kids feature, no imputation; 60% train, 40% held out. It showed why Q35 is needed: when nothing matters, A beats B1 in 9 to 23% of runs, and A0, the same method on format alone, does too.

| World | Finished | A beats B1 | A0 beats B1 | A beats A0 | Both |
| --- | --- | --- | --- | --- | --- |
| No effect | 200 | 21% | 23% | 6% | 6% |
| No effect | 1,000 | 17% | 26% | 3% | 3% |
| No effect | 2,000 | 9% | 19% | 6% | 4% |
| Format only | 200 | 12% | 20% | 4% | 3% |
| Format only | 2,000 | 1% | 1% | 1% | 0% |
| Features matter, moderate | 1,000 | 60% | 7% | 62% | 57% |
| Features matter, strong | 1,000 | 89% | 7% | 88% | 88% |

**Revision 2's run** matches the plan: no made-for-kids; the Shorts share read from 0 to 3 early videos; story types with a 15% labelling error, the most the hand check allows; channels with no early video imputed; 30% of channels with no pace history. "Ships" is Q35's rule: A beats B1 and A0.

| World | Train | Test | Ships |
| --- | --- | --- | --- |
| No effect | 600 | 400 | 1% |
| No effect | 600 | 800 | 1% |
| No effect | 600 | 1,400 | 5% |
| No effect | 1,000 | 1,000 | 1% |
| Format only | 600 | 400 | 1% |
| Format only | 600 | 800 | 1% |
| Format only | 600 | 1,400 | 1% |
| Format only | 1,000 | 1,000 | 1% |
| Features matter, moderate | 600 | 400 | 22% |
| Features matter, moderate | 600 | 800 | 48% |
| Features matter, moderate | 600 | 1,400 | 72% |
| Features matter, moderate | 1,000 | 1,000 | 77% |
| Features matter, strong | 600 | 400 | 70% |
| Features matter, strong | 600 | 800 | 91% |
| Features matter, strong | 600 | 1,400 | 95% |
| Features matter, strong | 1,000 | 1,000 | 94% |

What the two runs show:
- **The spec's rule alone is fooled; Q35's isn't.** With full data, A beats B1 in 9 to 23% of runs when nothing matters, and A0 does as often, so the win is how formats are pooled. With Q35's rule, false wins fall to 0 to 6% with full data and 1 to 5% with the plan's data. That is near the 2.5% a 95% range allows; with 100 runs a row, each figure carries about 2 points of noise.
- **Realistic data cuts the power sharply.** At 600 to train and 400 to test, a moderate effect is found 22% of the time with the plan's data, against 57% with full data. Three early videos, label errors and imputation blur the features.
- **The test set matters most.** At 600 to train, going from 400 to 1,400 test channels raises the chance of finding a moderate effect from 22% to 72%. Training on 1,000 and testing on 1,000 gives about the same as 600 and 1,400. Hence Q37's default.
- **Resampling whole formats** instead of channels gave figures within 4 points of each other in every row (a separate run at 500, 1,000 and 2,000 channels), so ranges resample channels.
- **Model B was not simulated.** Early views likely predict the 14-day result strongly, so B probably needs fewer channels than A. That is a guess (**Low** confidence); the planted tests only prove that B's code finds a planted effect.
- The prototype picks the penalty with random folds; the plan folds in enrolment order. That is not expected to change these figures (**Moderate** confidence, not checked).

## 8. Proof on synthetic worlds

Slice 5's planted generator gains a Shorts lean, story types, pace at enrolment and day-7 flags, each with a known effect. All IDs are `FIXTURE_`. Each world runs on 20 fixed seeds, so no test passes on one lucky seed.

| World | Planted | Must, over 20 seeds |
| --- | --- | --- |
| Features matter, strong, 2,000 channels | Shorts lean, pace and story type change the odds | A ships in at least 16 |
| Format only | Only format changes the odds | A ships in at most 3 |
| No effect | Nothing changes the odds | A ships in at most 3 |
| Leak | Failing channels post nothing early | A ships in at most 3. The same world with a hidden "posted nothing" flag ships in at least 16, which proves the test can see a leak and the imputation removes it. |
| Early views matter | Day-7 flags predict the result beyond A's features | B ships in at least 16 |
| Early views don't matter | Day-7 flags are noise | B ships in at most 3 |

They carry the `Slow` trait if they run over 2 minutes, as slice 5's did.

Other tests:
- A snapshot ignores rows written after its as-of time, and is written for a vanished channel.
- Every new row rejects an update; a prediction can't be saved at or after its due time, for a training channel, or twice.
- The split puts no channel in both sets, and channels enrolled just before the freeze are test channels.
- The scored channels are the first 1,400, under the freeze's own settings; a later settings change leaves a stored verdict unchanged.
- A second freeze waits for the first verdict, needs the owner's go-ahead after a "ships" or "B1 stays", and clears the stricter range.
- The freeze is blocked without a passed hand check.
- Each verdict produces its sentence, including "did not beat B1" and "not enough data, B1 stays in use".
- Fits are the same for the same records and seed; a level with too few successes gets no model.
- Retention deletes snapshots and predictions with their channel and a freeze's rows with it, on Postgres.

## 9. Files

- **Domain:** `ModelFeatureSnapshot`, `FormatModelFreeze`, `FormatModelVersion`, `FormatPrediction`, `FormatModelVerdict`, `FormatVerdictChannel`, `FormatModelKind`, `ModelVerdictKind`.
- **Application:** `Features/FormatPredictor/Models/` with `SnapshotWriter`, `PenalisedLogistic`, `ModelTrainer`, `FreezeRule`, `PredictionWriter`, `FreezeScorer`, `ShipRule`, `GetFormatPredictorModels` and its DTOs.
- **Infrastructure:** `ModellingStep` and its registration; EF configurations; the update check; `RetentionRegistry` entries; migration `AddFormatPredictorModels` and `scripts/migrate-add-format-predictor-models.sql`, with the triggers.
- **Api:** the `/models` endpoint. **Web:** the Models section of the results page.
- **Planning:** the prototype in `planning/format-predictor/prototypes/`.

## 10. Risks

1. **The test may be too small to see a real effect.** Even with the whole planned cohort, a moderate real effect is found about 7 times in 10 (section 7). A "B1 stays" verdict doesn't prove the features don't matter, and the page says so whenever A loses.
2. **Labelling may never run** (Q29). Then the freeze stays blocked and slice 7 is re-planned without story type.
3. **Ship rules stricter than the spec** (Q35, Q36, Q38). A false "Model A works" is less likely, a true one slower to show.
4. **Channels enrolled before slice 7 runs never get feature records** (3.1), so slice 7 should be deployed first.
5. **Q33 departs from "known before posting".** A channel's early videos stand in for its plan; a slow poster's second video may follow its first one's views.
6. **Older code:** the new endpoint, like the others, has no sign-in or rate limit. The host is on the owner's private network.
