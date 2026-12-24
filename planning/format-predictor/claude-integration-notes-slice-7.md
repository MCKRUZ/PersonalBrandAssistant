# Slice 7 plan: review findings and what changed

## Round 1 (revision 1 → 2), 2026-12-24

| # | Finding | Verdict | What changed |
| --- | --- | --- | --- |
| I1 | Split timing starves the test: training needs results due before the freeze, test needed an as-of time after it, so channels enrolled in the 57 days between were in neither set; with the 50-slot cap, the cohort could be fully enrolled before the first freeze. | Agree | Feature records written at each channel's as-of time (3.1). The split is now by result due time: due by the freeze trains, due after it tests (5.1). Channels enrolled in the 78 days before the freeze are all test channels. |
| I2 | The verdict wasn't pinned: "scored once" yet "computed when asked"; later settlements and settings changes could move it; the page showed only the latest freeze; automatic refreezes gave repeated looks. | Agree | Verdict and its channels stored, append-only, with the outcome-settings hash (4.1, 5.3). The first 1,400 scored channels under the freeze's own settings. Every verdict stays on the page (6). Q38: refreeze after a verdict needs the owner's go-ahead and a stricter range. |
| I3 | Channels that vanished before their as-of time were dropped: selection on survival, against spec section 5; no channel vanish time exists to filter on. | Agree | Every enrolled channel gets a record and predictions, vanished or not (3.1). No status filter. |
| I4 | The as-of rule didn't cover every input: publish time has no lasting source; `LikelyShort` can change later; labels and labeller version weren't pinned; training and test had different label waits. | Agree | Records fix all inputs at the as-of time. Publish time from `EarlySettleBy` minus 9 days. Labeller version recorded. One 7-day label wait for every channel (3.1, 3.2). |
| I5 | Inherited gates missing: Q30 hand check, Q29's re-plan, view-count epochs, quitters, `Source`. | Agree | Freeze blocked without a passed hand check (5.1). Risk 2 now follows Q29. Epochs in 5.4. Training set is slice 5's as-counted view, quitters as failures (3.3). Every new table carries `Source`. Relevance-ordered channels: checked, none exist (date order only, slice 5). |
| I6 | The A against B comparison was undefined: different as-of times, different channel sets. | Agree | Scored channels need all four predictions; every test channel reaches day 30 before its result is due (5.2, 5.3). |
| I7 | A delete trigger would fight the retention cascades; predictions could outlive their version. | Agree | No delete trigger; only updates are blocked. Predictions cascade with their version and channel; cascades tested on Postgres (4.2, 4.3). |
| I8 | "Ships" meant nothing; Shorts and long not reported separately; no range on Brier; no feasibility and work-per-video columns; slice 8's owner predictions blocked. | Agree, except the slice 8 schema | Section 6 now says what changes when A ships, with ranges and counts and the two columns beside it. Brier carries a range; Shorts, long and unknown splits reported (5.3). Slice 8 adds the owner subject itself: slice 7 doesn't build what it doesn't use. |
| I9 | The sizes rested on a model unlike the plan's (made-for-kids, full data, no label error, no imputation), and the bootstrap resampled channels, not formats. | Agree | Prototype rerun to match the plan (section 7). Resampling by format was measured: same figures as by channel, so channels are kept. The realistic run lowered the power sharply, which changed the default sizes (Q37). |
| N1 | A0 beating B1 when nothing matters is a real Brier gain, not a false win; ask whether A0 should replace B1. | Agree | Q35 reworded; Q39 added. |
| N2 | Q33 goes beyond "known before posting". | Agree | Flagged as a departure in Q33 and risk 5. |
| N3 | Calibration bins undefined; equal-width bins are mostly empty at 10%. | Agree | 5 bins of equal channel count, plus mean predicted against observed with a range, against B1. |
| N4 | 100,000 views will have almost no successes; formats with no training channel. | Agree | A level with fewer than 20 training successes gets no model; an empty format gets the overall rate (3.3). |
| N5 | One seed per planted test. | Agree | 20 seeds per world, with pass counts (section 8). |
| N6 | `PredictedAt` from the app clock. | Agree | Database `now()`. |
| N7 | No per-channel predictions or coefficients in logs. | Agree | Stated in 4.3. |

## Round 2 (revision 2 → 3), 2026-12-24

| # | Finding | Verdict | What changed |
| --- | --- | --- | --- |
| I1 | The capped cohort can't supply 1,400 test channels once some results are missing, so scoring would always wait for `ScoreBy`; once slots are full, later freezes have no new channels; time-filled slots skew the format mix between training and test. | Agree | Scoring when every test channel's result is due, or at `ScoreBy`, minimum 400 (Q37, 5.3). "Not enough data" now says a retry needs more slots, the owner's decision. Format mix shown per freeze and named as outside the prototype (5.1). |
| I2 | The hand-check gate checked only the current labeller version, while snapshots keep whatever version they read; check samples expire; fixtures can never pass the gate. | Agree | Every labeller version in the training snapshots must have passed, read from `LabellerVersionRecord.CheckGate`; labels from a version that never passed are treated as missing (5.1). Fixture rows exempt, as `LabelledViewBuilder` does. |
| I3 | Q38's ranges (95%, 97.5%, 98.3%) don't share a fixed budget; a true/false setting approves every later freeze; a later "B1 stays" after a "ships" was undefined. | Agree | Ranges 95%, 97.5%, 98.75% (one-sided 2.5% + 1.25% + 0.625%, under 4.4% in all), at most three freezes, approval by freeze number, and the latest scored verdict decides the model in use (Q38). |
| I4 | The owner table fed a planned pace into a feature learned from pre-enrolment pace; uploads, age and story weights undefined; the 200 refits had no home. | Agree | The table is for a brand-new channel (no uploads, age 0, the "no history" case), story types weighted by the training mix, refits stored with the version (6, 4.1). The owner-pace setting is gone. |
| I5 | Imputation by training averages can't happen in a snapshot written before any training set exists. | Agree | Snapshots keep missing values missing; each freeze imputes and stores its averages (3.1, 3.2, 4.1). |
| I6 | A test channel near day 78 can have its videos' day-14 rows settled at prediction time, against the spec's literal "before the outcome is known". | Agree | "Known" defined as the channel's result being due; the page states it; no model reads day-14 rows (4.2). |
| N1 | `EarlySettleBy` minus 9 is hard-coded; use `VideoSettler.PublishBasis` and store the publish time. | Agree | Done (3.2). |
| N2 | Labels and late snapshots: filter on `LabelledAt`; day-7 rows on their deadline; a world where failing channels' videos vanish before labelling. | Agree | Done (3.1, 3.2, section 8 leak world). |
| N3 | The prototype raised the overall rate above 10%, used 1,000 resamples, shared a seed between two rows, lacked uploads and age, and overstated the label error. | Agree | Rerun with the rate held at 10%, 2,000 resamples, distinct seeds, uploads and age as no-effect features, and the label error stated as about 13%. Power fell: moderate 39%, strong 83% at 600/1,400 (section 7). |
| N4 | Too few successes at 10,000 views would leave no model and no verdict. | Agree | A freeze needs at least 20 training successes at 10,000 (5.1). |
| N5 | Q37's "about half". | Agree | Reworded with the new figures. |
| N6 | `ON DELETE SET NULL` would fire the update trigger during retention. | Agree | No key uses it (4.2). |
