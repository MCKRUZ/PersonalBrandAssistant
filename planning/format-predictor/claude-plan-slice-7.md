# Format Predictor: implementation plan, slice 7 (Models A and B)

Revision 1, 2026-12-24. Draft for the owner's review, not yet reviewed.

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
| **A. Build** | The models, the frozen-version and saved-prediction tables, the scoring and the verdict, a Models section on the results page. Proved on synthetic worlds whose answer is planted. | Plan approval |
| **B. The real verdict** | The same code, run on live channels until a frozen version is scored. No new code. | YouTube's approval, `DerivedMetricsApproved`, live labelling (Q29), the 85% hand check (Q30) and enough finished channels (section 7) |

**What Part A can't show.** Whether Model A or Model B works on YouTube. Synthetic worlds prove the code finds a planted effect and finds none when there is none. They say nothing about real channels.

**When Part B can answer.** A channel's result is due 78 days after enrolment (slice 5). With the sizes in section 7, the first verdict needs at least 600 channels with a finished result to freeze the models, then 400 more channels enrolled after the freeze, each finishing 78 days after its enrolment. How long that takes depends on how fast discovery fills formats, which only slice 6's live week measures; it is many months at best. Without `DerivedMetricsApproved`, a channel is deleted 29 days after it is found, so no channel ever finishes and the models never freeze. The page says so.

## 1. Rules for this slice

The policy pages were re-read for slice 6 on 2026-12-23; slice 7 makes no YouTube calls, so they were not re-read. The points that bind the models:

| Rule | Source | Effect on slice 7 |
| --- | --- | --- |
| Stored YouTube metadata (duration, made-for-kids, category, text) is deleted or refreshed within 30 days, approval or not, and deleted when its video vanishes | `policy-notes.md` 1 and 2.2; retention sweeper | A model can't learn from these fields for vanished videos. Copying them into a prediction row would keep them past their clock. |
| Our derived figures may be kept up to 36 months once approved | Derived-metrics policy | Saved predictions and fitted models are derived metrics. They follow the derived clock: 29 days without approval, 36 months with it. |
| Our numbers must be visibly ours | Derived-metrics policy, `policy-notes.md` 2.4 | Every model figure carries `source: "ours"` and the page's "ours, not YouTube's" label. |
| No model file built from collected data in the public repo | Handoff section 8 | Fitted models live only in the database (section 4). The repo holds code and synthetic fixtures only. |

## 2. Owner decisions

All proposals, with defaults. The owner can accept them all or change any.

- **Q32. Made-for-kids and category are left out of Model A.** The handoff names made-for-kids as an example feature. It is YouTube metadata: deleted 29 days after its last refresh and at once when the video vanishes (verified in `RetentionSweeper`). A video that vanishes is mostly a failing one, so "unknown" would teach the model that unknown means failure: a leak. Keeping a copy in our own rows would break the 30-day rule. The alternative is to keep it only for videos that never vanish, which trains on survivors. Neither is honest, so the default leaves both out and the page says so.
- **Q33. A channel's content is read from its first window videos, up to day 21.** Model A asks "should I start this?", so its features describe the channel's plan: format, Shorts or long, story type, pace. Every tracked video is posted after enrolment (verified: tracking registers only videos published in the 60-day window). A channel that does well may change what it posts, so content read late in the window carries the outcome back into the features. The default reads the Shorts share and story types from window videos published in the first 21 days after enrolment, at most 3, before most channels have seen a day-14 result. The alternative, all window videos, is more data and a leak.
- **Q34. Posting pace comes from before enrolment.** Pace after enrolment is driven by the outcome (slice 5 finding D7). Model A uses `UploadsPerWeekAtEnrolment`, `UploadsSeenAtEnrolment` and `AgeAtEnrolmentDays`, all fixed at enrolment.
- **Q35. A model must also beat its own method without the new features.** Found in this plan's prototype (section 7): in a world where nothing matters, a regularised logistic model on format alone beats B1 in 19 to 26% of runs, because it pulls the formats together harder than B1 does. Model A would then "beat B1" without any feature helping. The default ship rule for A: it beats B1 **and** it beats A0, the same method on format alone, each with the 95% range above zero. A beating only B1 is reported as "a smoother format rate beats B1; the features add nothing". The spec's rule is kept and one condition is added, so this departs from its wording; it doesn't weaken it.
- **Q36. Model B's ship rule.** The spec gives none. The default mirrors Q35: Model B ships only if it beats Model A on the same channels at the same moment, and beats the model currently used for "should I start this?" (A if it shipped, else B1), each with the 95% range above zero.
- **Q37. Sizes and the scoring point are fixed in advance** (section 7): freeze at 600 finished training channels, score once 400 frozen-version predictions have finished, or after 270 days, whichever comes first. A frozen version is scored once. A third answer is allowed: not enough data.
- **Q11 (open since slice 3). The day-7 tolerance.** Built with the default: on time from 7 to 8 days, late from 8 to 9, missing past 9. Model B is its first user, so it needs the owner's yes now. Model B counts a late day-7 reading as known, like day 14 does.

## 3. The two models and what they may see

### 3.1 The prediction moment

Each model predicts for a channel at a fixed moment after enrolment, its **as-of time**. Everything it reads must be known by then:
- **Model A:** as-of is enrolment + 21 days.
- **Model B:** as-of is enrolment + 30 days. A video published by day 21 has its day-7 reading settled by day 30, the latest moment Q11's tolerance allows.

A channel that vanished before its as-of time gets no prediction from either model. Its result is already decided, and the same filter applies to training and to scoring.

### 3.2 Features

| Feature | Model | Stored in | Known by | Deleted | For a vanished channel | Why it is allowed |
| --- | --- | --- | --- | --- | --- | --- |
| Search format | B1, A0, A, B | `CohortChannel.StratumFormatId` | Discovery | With the channel (derived clock) | Kept | B1's own grouping (Q16) |
| Pace at enrolment (uploads a week) | A, B | `CohortChannel.UploadsPerWeekAtEnrolment` | Enrolment | With the channel | Kept | Counted before enrolment (Q34). Null for a channel with too short a history: the value is set to 0 and a flag says "no history", which is known at enrolment and not driven by the outcome. |
| Uploads seen at enrolment | A, B | `CohortChannel.UploadsSeenAtEnrolment` | Enrolment | With the channel | Kept | Fixed at enrolment |
| Channel age at enrolment | A, B | `CohortChannel.AgeAtEnrolmentDays` | Enrolment | With the channel | Kept | Fixed at enrolment |
| Shorts share of early videos | A, B | `CohortVideo.LikelyShort` of window videos published by day 21, at most 3 | As-of | With the channel | Kept, frozen at settle | Derived from duration. Q33. |
| Story-type mix of early videos | A, B | `VideoLabel.StoryType` of the same videos | As-of, once labelled | With the channel | Kept | Our label. Needs Q29 and Q30. |
| Early videos reaching 1,000 and 10,000 views at day 7 | B | `CohortVideoOutcome` (day 7) `ReachedLevel1`, `ReachedLevel2` of the same videos | Day 30 | With the channel | Kept, written as missing if never read | Our derived flag. No view count is stored or read. |

**Left out:** made-for-kids and category (Q32); subscribers at enrolment, a YouTube statistic deleted when the channel vanishes, so it trains on survivors; any count of videos posted after enrolment (Q34); day-14 readings, which are part of the outcome itself.

**No missing-value flags on early content.** A channel with no labelled early video by its as-of time gets its format's training average for the Shorts share and the story-type mix, with no flag. A flag would let the model learn "posted nothing yet, so it fails", which tells the owner nothing about what to start. Model B's day-7 shares are imputed the same way. A day-7 reading of a video deleted before day 7 counts as not reaching the level, the day-14 rule (slice 3, point 8); a reading missing for any other reason is left out of the share.

**One rule enforces the as-of time.** `ModelFeatureReader` takes the as-of time and reads only videos published by then and day-7 rows settled by then. A test plants rows after the as-of time and checks that the features don't change.

### 3.3 Model form

- **B1** is slice 5's estimator, refitted on the training channels only. Its prediction for a channel is the posterior mean rate of the channel's search format. The results page's B1, fitted on all channels, is not used here.
- **A0, A and B** are logistic models with an L2 penalty, fitted by iteratively reweighted least squares on MathNet's linear algebra (already referenced; no new package). The format effects are penalised, so a small format is pulled toward the overall rate, as B1 does. The penalty is picked from a fixed list by 5-fold cross-validation on the training channels, folded in enrolment order.
- Each model is fitted separately for each level (1,000, 10,000 and 100,000 views). **The ship decision uses 10,000 only**, the handoff's headline. The other two are reported, never used to ship.
- All fits use a fixed seed, so the same channels always give the same model.

## 4. Saved predictions and frozen versions

### 4.1 New tables

**`FormatModelVersion`** (one row per model, level and freeze):
- `Id`, `Kind` (`B1`, `A0`, `A`, `B`), `Level`, `FrozenAt`, `TrainingChannelCount`, `TrainingSuccessCount`, `FeatureSetVersion`, `Seed`, `Penalty`;
- `Parameters`: the fitted figures as JSON (B1's grid summary or the logistic coefficients). These are derived metrics and never leave the database;
- `FreezeId`, which groups the models frozen together so they are scored on the same channels;
- the scoring plan fixed at freeze: `TestTarget`, `ScoreBy`.

**`FormatPrediction`** (one row per frozen version and channel):
- `Id`, `FormatModelVersionId`, `CohortChannelId`, `AsOf`, `PredictedAt`, `Probability`;
- `Features`: the derived values the model read, as JSON. Never a title, a YouTube metadata field or a view count.

### 4.2 Never edited

- A unique index on (`FormatModelVersionId`, `CohortChannelId`).
- A Postgres trigger rejects every `UPDATE` on both tables. A `DELETE` is allowed, because retention must delete; a second trigger rejects a delete of a prediction whose channel still exists.
- An EF `SaveChanges` check refuses a modified `FormatPrediction` or `FormatModelVersion` before it reaches the database, with a clear error.
- **Saved before the outcome is known.** A prediction is refused when `PredictedAt` is at or after the channel's result due time (enrolment + 78 days), or before its as-of time. A test tries both.

### 4.3 Retention

Both tables are derived. They join `RetentionRegistry`:
- a prediction cascades with its channel, so it follows the channel's derived clock;
- a frozen version follows the derived clock on `FrozenAt`.

Without approval, nothing is ever frozen, so these rules never act on live data.

## 5. The test

### 5.1 Freezing

A daily step, `ModellingStep`, runs after labelling in the collector pass. It makes no YouTube calls, so it has no quota cost. Its codes are `Finished`, `NothingToDo`, `Misconfigured` and `Error`; none fails a quota day (Q26).

- It freezes a new set of versions (B1, A0, A and B at each level) when 600 channels have a settled result at 10,000 views that isn't missing, and no earlier freeze is still being scored.
- The training channels are those with a settled result by the freeze time. A channel never trains the freeze that scores it.
- Freezing is automatic, so no one picks a convenient moment.

### 5.2 Predicting

Each run, for every channel whose as-of time has passed since the freeze, the step saves each frozen model's prediction, once. A channel whose as-of time passed before the freeze is in neither set for that freeze.

If the labels for its early videos are still waiting, the step waits up to 7 days past the as-of time, then imputes as in 3.2 and records that it did.

### 5.3 Scoring, once

A freeze is scored when 400 of its predicted channels have a settled result, or at its `ScoreBy` date (freeze + 270 days), whichever comes first. The score is computed when asked and never stored, so it can't drift from the saved predictions:
- **Brier score** per model, on the same channels, results counted as settled;
- **paired gain** for each comparison in Q35 and Q36: per channel, the comparison model's squared error minus the candidate's, averaged;
- **95% range** of each gain from 2,000 bootstrap resamples of channels, fixed seed;
- **calibration:** mean predicted against observed, and a 5-bin table of predicted against observed, each bin with its channel count;
- **worst case:** the same gains with missing results counted as failures, shown beside the headline and never used to ship;
- the counts behind every figure.

**Three verdicts:**
1. **Model A ships:** both gains of Q35 have their range above zero.
2. **B1 stays:** the freeze was scored and A didn't meet Q35. The page says "Model A did not beat B1. We use B1." It names which condition failed.
3. **Not enough data:** the `ScoreBy` date passed with fewer than 400 settled channels. The page says how many there were. A later freeze tries again on new channels.

Model B gets the same three verdicts under Q36.

A verdict is final for its freeze. A new freeze starts only when the last one has its verdict, and it is scored only on channels predicted after it froze.

## 6. What the owner sees

A **Models** section on the results page, under the format table. It reads the latest freeze:
- one plain sentence per model: waiting for N more finished channels to freeze; frozen on a date, predicting, X of 400 finished; or its verdict;
- for a scored freeze, a table per level with model, channels, Brier score, gain over each comparison with its 95% range, and calibration. Every figure is marked as ours;
- the left-out features and why (Q32).

`GET /api/format-predictor/models` serves it (MediatR query, as slice 5's results).

A clickable mockup of the section, with sample data and labelled as a mockup, goes to the owner before the frontend is built, per the screens-first rule.

## 7. Sizes, from the prototype

`planning/format-predictor/prototypes/model_a_prototype.py` simulates the test: 40 formats, an overall rate of 10%, channels held out in enrolment order (60% train, 40% test), and the ship rules above. 100 runs per row.

"Ships" is the share of runs in which the rule passes. "Finished" counts training and held-out channels together.

| World | Finished | A beats B1 | A0 beats B1 | A beats A0 | Ships (Q35: both) |
| --- | --- | --- | --- | --- | --- |
| No effect | 200 | 21% | 23% | 6% | 6% |
| No effect | 500 | 23% | 22% | 5% | 5% |
| No effect | 1,000 | 17% | 26% | 3% | 3% |
| No effect | 2,000 | 9% | 19% | 6% | 4% |
| Format only | 200 | 12% | 20% | 4% | 3% |
| Format only | 500 | 6% | 11% | 2% | 1% |
| Format only | 1,000 | 2% | 8% | 1% | 0% |
| Format only | 2,000 | 1% | 1% | 1% | 0% |
| Features matter, moderate | 200 | 25% | 13% | 22% | 13% |
| Features matter, moderate | 500 | 41% | 9% | 38% | 32% |
| Features matter, moderate | 1,000 | 60% | 7% | 62% | 57% |
| Features matter, moderate | 2,000 | 83% | 2% | 82% | 79% |
| Features matter, strong | 200 | 41% | 11% | 38% | 27% |
| Features matter, strong | 500 | 70% | 6% | 72% | 69% |
| Features matter, strong | 1,000 | 89% | 7% | 88% | 88% |
| Features matter, strong | 2,000 | 98% | 10% | 98% | 98% |

"Moderate": going from all long videos to all Shorts multiplies a channel's odds by about 5, one standard step of pace by about 1.6, and story types differ by about 1.6 times either way; made-for-kids lowers the odds by about 40%. "Strong": about 11, 2.2 and 2.2 times. Neither is measured: no one knows how much these features matter on YouTube.

What the table shows:
- **The spec's rule alone is fooled.** When nothing matters, A beats B1 in 9 to 23% of runs, against the 2.5% a 95% range should allow. The cause is shown by the A0 column: the same method on format alone beats B1 as often, so the win comes from how the formats are pulled together, not from any feature. Q35's added condition brings false wins down to 3 to 6% with no effect and 0 to 3% with format only. That is still above 2.5%; with 100 runs a row, the figures carry about 2 points of noise.
- **The default sizes, 600 to freeze and 400 to score (1,000 in all),** find a moderate effect 57% of the time and a strong one 88% of the time. Finding a moderate effect 4 times in 5 needs about 2,000 finished channels: the whole planned cohort, each needing 78 days.
- **Model B was not simulated.** Early views are likely to predict the 14-day result strongly, so B probably needs fewer channels than A. That is a guess (**Low** confidence); the planted tests prove only that B's code finds a planted effect.
- The prototype picks the penalty with random folds; the plan folds in enrolment order. The difference is not expected to change these figures (**Moderate** confidence, not checked).

## 8. Proof on synthetic worlds

Slice 5's planted generator gains features: a Shorts share, story types, pace at enrolment and day-7 flags, each planted with a known effect. All IDs are `FIXTURE_`.

| World | Planted | Must |
| --- | --- | --- |
| Features matter | Shorts share, pace and story type change the odds | A ships |
| Format only | Only format changes the odds | A doesn't ship. A0 beating B1 is reported, if it happens |
| No effect | Nothing changes the odds | Neither A nor A0 ships |
| Leak | Channels that fail post nothing early; a hidden "posted nothing" flag would predict failure | A doesn't ship. A variant with the flag does, which proves the test can see the leak and that the plan's imputation removes it |
| Early views matter | Day-7 flags predict the result beyond A's features | B ships |
| Early views don't matter | Day-7 flags are noise | B doesn't ship |

The planted test uses the sizes of section 7 and its seeds, and carries the `Slow` trait if it runs over 2 minutes, as slice 5's did.

Other tests:
- The feature reader ignores rows after the as-of time (3.2).
- A prediction can't be updated, can't be saved at or after its channel's due time, and can't be saved twice (4.2).
- A training channel is never in its own freeze's test set.
- A freeze is scored once, by its own rule, and a second freeze waits for the first verdict.
- Each verdict produces its sentence, including "did not beat B1".
- The fits are the same for the same channels and seed.
- Retention deletes predictions with their channel and frozen versions on the derived clock.

## 9. Files

- **Domain:** `FormatModelVersion.cs`, `FormatPrediction.cs`, `FormatModelKind.cs`.
- **Application:** `Features/FormatPredictor/Models/` with `ModelFeatureReader`, `PenalisedLogistic`, `ModelTrainer`, `FreezeRule`, `PredictionWriter`, `FreezeScorer`, `ShipRule`, `GetFormatPredictorModels` and its DTOs.
- **Infrastructure:** `ModellingStep.cs` and its registration; EF configurations; the append-only check; `RetentionRegistry` entries; migration `AddFormatPredictorModels` and `scripts/migrate-add-format-predictor-models.sql`, with the two triggers.
- **Api:** the `/models` endpoint.
- **Web:** the Models section of the results page.
- **Planning:** the prototype in `planning/format-predictor/prototypes/`.

## 10. Risks

1. **The cohort may never be big enough.** With 1,000 finished channels the test has about an even chance of finding a moderate effect (section 7). A "B1 stays" verdict at that size doesn't prove the features don't matter; the page says so. A bigger test needs more of the planned 2,000 channels, more months, or a quota increase, which is already in the application.
2. **Labelling may never run** (Q29). Without story type, Model A is A0 plus pace, age and the Shorts share. The plan still runs; the page lists story type as unavailable. If YouTube says no to titles, that is the re-plan Q29 already names, smaller than a full one.
3. **Ship rules more careful than the spec** (Q35, Q36). They make a false "Model A works" less likely and a true one slower to show.
4. **One freeze at a time** means one verdict per scoring period. A shorter period means fewer test channels and more "not enough data".
5. **Older code:** the new endpoint, like the others, has no sign-in or rate limit. The host is on the owner's private network.
