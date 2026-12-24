# Format Predictor: implementation plan, slice 5 (B0, B1 and the results page)

Revision 3, 2026-12-23. **Approved by the owner, 2026-12-23**, with every proposed default, the starting belief, MathNet.Numerics and the slice 2 enrolment change.
- Revision 2 folded in review round 1.
- Revision 3 answers review round 2 by changing how a channel enters the sample (owner decision Q23). Two rounds of findings traced to one root cause: a channel got its slot only after posting 3 videos, and posting is tied to success. Every patch to the estimate left another leak.
- `claude-integration-notes-slice-5.md` lists each finding and what changed.

This plan extends `claude-plan.md` (slices 0 to 2), `claude-plan-slice-3.md` and `claude-plan-slice-4.md`. Their rules still hold, except where section 2 changes slice 2's enrolment: synthetic `FIXTURE_` data only, both flags off by default, official API only, every rate with its denominator and range.

**Stacking.** Pull requests #65 (slices 0 to 2), #66 (slice 3) and #67 (slice 4) were open when this was written; the owner said he will merge all three. The branch `format-predictor/slice-5` starts from slice 4's head and is rebased onto `v2-rebuild` once they merge.

## What slice 5 delivers

The handoff's slice table:
- **Delivers:** B0, B1 and a results page.
- **Done when:** every rate shows sample size, range and failures.

The handoff's own words:
- The question (section 1): "If I start a new channel in format X today, what is the chance its typical video passes 10,000 views, and how sure are we?"
- Section 2:
  - every rate shows its denominator, including failed channels;
  - "can AI make this" and "work per video" sit beside the probability, never blended into it;
  - "Always report Shorts and long videos separately";
  - every number comes with a range and its sample size.
- **B0:** "one overall success rate for all channels."
- **B1:** "a success rate per format, pulled toward the overall rate when the sample is small (beta-binomial), with a 90% range."
- "With 50 channels, a true 10% success rate is only known to within about 8 points either way. Show that uncertainty."
- "In slice 5, also generate a synthetic dataset where the true answer is known, and show that the code recovers it. Include one where format has no effect, and show that the code finds nothing."
- "The results page should answer three things: which formats have the best odds, how sure we are, and what we would need to see to change our minds. Label every derived figure as ours, not YouTube's."
- "If the evidence says no format is a good bet, report that. Do not produce a winner because I asked for one."

**What it can't show yet.** Every real result needs live data, which waits for slice 6 and the owner's approval.
- Until `DerivedMetricsApproved` is true, every stored result row is deleted at 29 days. A channel's result takes about 78 days.
- So with the default flags, no channel ever resolves, and the page says why instead of showing zeros.
- The planted-answer tests (section 7) prove the maths. They run in approved mode, as slice 3's lifecycle tests do.
- The owner sees the page with data through screenshots of a planted world loaded into a throwaway database (section 7.4).

## Owner decisions

| # | Decision | Status |
| --- | --- | --- |
| Q16 | **Which format a channel counts under.** The headline groups channels by their **search format** (`CohortChannel.StratumFormatId`). The **labelled format** (Q14) is shown beside it, with how often the two agree, and as a second, marked table. | **Owner, 2026-12-23** |
| Q23 | **A channel claims its slot when first found.** A young, small channel takes one of its format's 50 slots at its first evaluation, in found order. "At least 3 uploads" stops being an entry rule; posting becomes something we observe. **Replaces Q21** ("keep following waiting channels"): no channel is left waiting. Changes the handoff's literal enrolment rule and slice 2's code (section 2). | **Owner, 2026-12-23** |
| Q8 | **Quitters.** Every rate is shown two ways: quitters counted as failures (the headline) and quitters left out (the optimistic figure). A third figure, the worst case, comes from review round 3 (section 3 rule 7). **Proposed reading under Q23:** the headline judges every enrolled channel by its own videos, and one that posts nothing in its window is a failure. The optimistic figure leaves out channels with fewer than 3 uploads by the end of their window, before discovery included. That is the handoff's own test of a real channel. A channel with 2 videos that both pass 10,000 views is a success in the headline, because we watched it happen. **This departs from the owner's words** "quitters counted as failures": under this reading a quitter that posted fewer than 3 videos fails only when its videos fail. The literal reading would mark every such channel a failure whatever its views. That makes the headline partly a measure of posting, not of the format's odds. **Settled: judged by its videos.** The handoff's outcome is the channel's median video, so a channel whose videos passed is not marked a failure. To keep the choice visible, every rate carries `QuitterSuccesses`, the quitters counted as successes; Successes minus that number is the literal reading. | Owner, 2026-12-22; **reading left to Claude by the owner, 2026-12-23** |
| Q9 | **Day-14 reading rule.** On time to 15 days, late to 16, missing after. | Owner, 2026-12-22 |
| Q10 | **The channel's median video.** A channel reaches a level when **at least half** of its settled videos reach it. Missing results are left out and shown beside it. A video removed or made private before day 14 counts as not reaching. | **Owner, 2026-12-23** (approved as proposed) |
| Q17 | **Too many missing results.** A channel whose missing results are **more than half** of its window videos has no result, counted as "missing". | **Owner, 2026-12-23** (approved as proposed) |
| Q18 | **Poorly watched channels.** A channel is poorly watched when its successful uploads checks cover **less than 80%** of the days its window was open, counted from `EnrolledAt`. No coverage row at all counts as no checks. Such a channel is left out and counted beside every rate. The rule never applies to a channel that vanished during its window. | **Owner, 2026-12-23** (approved as proposed) |
| Q19 | **When the page names a best format.** All of these must hold: <br>- the pre-set headline view (10,000 views, quitters as failures, search format, all lengths); <br>- the spread test (4.4) says formats differ at the 10% level; <br>- the leader beats **every** other format with at least 90% probability each. <br>Only on the default epoch; splits never name one. | **Owner, 2026-12-23** (approved as proposed) |
| Q20 | **Posting pace.** Shown as a split, by pace **at enrolment**; not used to re-weight the rates. | **Owner, 2026-12-23** (approved as proposed) |
| Q22 | **"No format is a good bet."** The page says so when **every** format's headline upper bound is below **10%**. A setting. | **Owner, 2026-12-23** (approved as proposed) |

Q11 (the day-7 tolerance) is needed only by Model B in slice 7 and stays open.

## 1. Who is in the sample

Each rate is over **enrolled channels**, never videos. With Q23, every channel found by a date-ordered search ends in exactly one group, and the funnel (section 5) shows every group, overall and per format:

| Group | Meaning | In a rate? |
| --- | --- | --- |
| Out of scope | Rejected at first sight: too old, over the subscriber cap, hidden subscribers, unaffordable upload history, age unknown | No; counted per rule, so the reader sees what each rule removed (Q8) |
| Format full | Found after its format's 50 slots were taken | No; counted. Slots fill in found order, which is fixed before any result exists. |
| Evaluation failed | Gave up after the retry limit (a technical failure) | No; counted |
| Vanished before evaluation | Disappeared before its first evaluation | No; counted |
| Waiting for evaluation | A candidate not yet evaluated | Counted as still running |
| **Enrolled** | `EnrolledAt` set, including channels that later vanished | **Yes**, and resolves by section 3 |

**Complete cohorts only.** A channel's result is due about 78 days after enrolment: the 60-day window, 2 days' grace, then 16 days for the last video's day-14 reading. Rates use only channels **enrolled at least 78 days ago**. An older channel that is still unresolved is shown as **overdue**, never dropped. Younger channels count as still running. Because every enrolled channel resolves on the same clock, a snapshot can't overweight fast outcomes.

**Two stated limits** (shown on the page, and in the review brief):
- **Discovery searches videos**, so a channel that posts more is likelier to be found. Quitters post least, so quitting is probably **undercounted**, and the headline is probably a little optimistic. Nothing in the data can correct this, because the missed channels were never seen.
- **Rates are pooled over enrolment dates** within one view-count epoch. This assumes a format's odds don't drift within an epoch.

The only discovery order ever built is date order (`Discovery_AlwaysDateOrder` pins it), so no winner-biased channel exists to exclude.

## 2. Changes to slice 2's enrolment (Q23)

1. **One evaluation, at first sight.**
   - **Rules, in order:** subscribers visible; under the subscriber cap; affordable upload history; format not full (still a cheap rule, so a full format costs no history read); then age under 120 days, from the history read. A channel that passes all of them is enrolled.
   - **Removed:**
     - the `MinimumUploads` rule;
     - the `Deferred` status and outcome;
     - the weekly re-check, with `DeferredRecheckDays` and the `NextEvaluationAt` column;
     - `IsFirstEvaluation`;
     - the `NeverReachedMinimumUploads` label and its status bucket.

     The code is replaced, not left switched off.
   - The enum values that remain keep their numbers, and a test pins them.
   - `RulesVersion` is bumped.
   - Retry-on-error for candidates is unchanged.
   - **Found order is already the evaluation order.** `LoadDueAsync` sorts due channels by `FirstFoundAt`, then `ChannelId` (read 2026-12-23), and a test pins it. One known gap: a channel whose evaluation errors is retried in a later run, and a channel found after it can take the last slot meanwhile. The funnel counts evaluation errors, so the size of this gap is visible.
2. **Two derived figures stored at enrolment** on `CohortChannel`, our own observations on the Derived clock:
   - `UploadsSeenAtEnrolment` (int): public uploads in the history read **published before `EnrolledAt`**. The history read happens slightly after the decision time, so a video published in between would otherwise be counted again as a window video;
   - `UploadsPerWeekAtEnrolment` (double): those uploads ÷ the weeks since the first upload, with a 2-week minimum, so a brand-new channel isn't counted as posting many videos per week.
3. **Migration** `AddFormatPredictorResults`, with `scripts/migrate-add-format-predictor-results.sql` (idempotent, not applied).
   - It adds the two columns and drops `NextEvaluationAt`.
   - No live data exists, so nothing is converted. A developer database with old `Deferred` fixture rows is reset, which the script's header says.
4. **`EnrolmentEvaluator.cs` is split first.** It is 353 lines today. Its history reading and decision writing move to their own classes before anything is added.
5. **Effects:**
   - Quota falls, because weekly re-checks disappear.
   - Tracking quota per channel is unchanged: the daily uploads check costs the same, and the cap stays 50 per format.
   - The twin-world test that proves views can't affect enrolment keeps its purpose but not its shape. Today it advances the clock by `DeferredRecheckDays` between passes and asserts that `Deferred` and `NeverReachedMinimumUploads` occur, with uneven formats so re-checks happen (`EnrolmentViewBlindnessTests.cs`, lines 50 to 80). In its place:
     - one pass per batch of new candidates, with no re-check clock;
     - it asserts that `StratumFull`, `TooOld`, `AgeUndeterminable` and `Vanished` all occur, so the test can't pass by enrolling nobody;
     - one twin pair sits exactly on a format's last slot, so a views-driven change to the order would show;
     - it is broken once on purpose (views fed into the order) to show it fails.
   - Slice 2's enrolment tests are updated for the removed rule.
   - The status report's rejection buckets lose `NeverReachedMinimumUploads`.

Nothing else in the collector changes. In particular, tracking already watches every enrolled channel's uploads from `EnrolledAt`, so a channel enrolled with 1 or 2 uploads is tracked like any other.

## 3. One enrolled channel's result (`ChannelOutcomeRule`, pure, Application)

**Input:** the channel's facts, the level, and the reading-day settings.

**Output:** one of `Success`, `Failure`, `Missing`, `PoorlyWatched`, `CrossedViewCountChange`, `Overdue` or `StillRunning`. It also returns a flag saying whether the channel is a **quitter**, meaning fewer than 3 uploads by the end of its window, counting `UploadsSeenAtEnrolment` plus its window videos. The optimistic figure uses that flag (Q8).

The rules run in this order, and a test proves every channel lands in exactly one outcome:
1. **Still running or overdue.** A channel enrolled less than 78 days ago is still running. An older one is overdue if its window hasn't closed or a window video has no day-14 row.
2. **Vanished during the window** means `Status == Vanished` and the window closed before `EnrolledAt + ObservationDays + UploadsGraceDays`; a vanish closes the window early (`ChannelVanishRule` sets `WindowClosedAt`). A vanish after the window is ignored, so a later vanish can't change a result. A channel that vanished during its window is never left out. It is judged by the rules below on what we saw: with no window videos it fails (rule 5), and its videos removed before day 14 count as not reaching (rule 6).
3. **Poorly watched** (Q18). Never applied to a channel that vanished during its window. The window ends at the earlier of `WindowClosedAt` and `EnrolledAt` + 62 days.
4. **Crossed a view-count change.** The channel's span, `EnrolledAt` to `EnrolledAt` + 78 days, contains an epoch boundary. Such channels are left out of the rate and counted. This rule applies to every channel, vanished ones included: rule 2's "never left out" covers rule 3 (poorly watched) only. The test uses the channel's dates, not its videos, so a channel that posted nothing is treated exactly like one that posted. The channel's epoch is the one in force at `EnrolledAt`.
5. **No videos in the window:** failure. That includes a channel that vanished during the window.
6. **Each window video's day-14 row** is classified by slice 3 point 8's rule:
   - `OnTime` or `Late`: settled. Whether it reached the level comes from its stored flag for that level.
   - `Missing`, with `VanishedAt` set and `AbsentSince` at or before the row's **`DueAt`**: removed or made private before day 14. It is settled as not reaching. The rule uses `DueAt` because a vanished video's metadata, including its publish time, is deleted at once. A test runs with that metadata gone.
   - Any other `Missing`: missing.
7. **Too many missing** (Q17): the channel's result is missing. This rule falls hardest on channels that post little: one missed reading leaves a 1-video channel with no result, while a 10-video channel never loses its result that way. Channels that post little mostly fail, so dropping them flatters the rate. Two guards:
   - the funnel breaks the missing count down by window videos (1, 2, 3 or more);
   - every rate, B0 and each B1 row, also comes as a **worst case** with missing channels counted as failures, shown beside the headline. The 7.2 world plants a missing-reading rate and asserts the gap between the two;
   - a format can't be named best on the strength of missing channels (4.5).
8. Otherwise the channel is a **success** when at least half of its settled videos reached the level (Q10), and a **failure** if not.

The level is matched by value against each row's stored `Level1..3`. A row that doesn't store the asked level counts as missing for that level, and those rows are counted.

## 4. The estimates (pure, Application, `Features/FormatPredictor/Results/`)

### 4.1 The maths library
**Add `MathNet.Numerics` 5.0.0** to `PBA.Application`.
- It is MIT-licensed, and 5.0.0 was the newest listed release on 2026-12-23.
- Run `dotnet list package --vulnerable` before adding it. This is a Yellow step: announced, then done.
- It supplies Beta and Gamma sampling, `Beta.CDF` and `InvCDF`, and log-gamma.
- Reference-value tests come first, including a = 0.5 and very large b.
- `FormatPredictorArchitectureTests` bars only the OAuth client and the Google SDK, so the package is allowed (read 2026-12-23).

### 4.2 B0
A Jeffreys posterior, `Beta(k + 0.5, n − k + 0.5)`. Its 5th and 95th percentiles give the 90% range. At k = 0 the lower bound is 0, and at k = n the upper bound is 1 (Brown, Cai and DasGupta). The raw share k/n is shown beside it.

### 4.3 B1: a hierarchical beta-binomial, integrated over a grid
- **The model.** Each format's rate ~ Beta(μM, (1 − μ)M), where μ is the typical rate and M sets how strongly formats are pulled toward it.
- **Starting belief:** density ∝ μ(1 − μ) · M^(−3/2) on (logit μ, log M), which is p(a, b) ∝ (a + b)^(−7/2). This is **our measured choice, not a textbook default.** The usual weak prior for this model (Gelman et al., *Bayesian Data Analysis*, section 5.3) is p(a, b) ∝ (a + b)^(−5/2), which is M^(−1/2) on this scale. Ours leans further toward formats differing. The grid's lower edge, M = 1, therefore carries real weight and is part of the model, not just a grid limit. Both priors were measured (7.1).
- **The grid.**
  - logit μ: **60 points**, centred on B0, spanning ±6 of B0's standard deviations on the logit scale (at least ±0.3). If the two outermost rows at either end hold 0.1% of the weight or more, the range doubles and the grid is refitted, up to 8 times the start. A test pins this. Without it the prototype found up to 7.3% of the weight at the edge in the rare-level world.
  - log M: **60 points**, evenly spaced from 0 to log 100,000.
  - Each grid point is weighted by the starting belief times the beta-binomial likelihood of every format's counts.
- **Draws.** 8,000 draws with a fixed seed. Each draw picks a grid point by its weight, then each format's rate from Beta(μM + k_g, (1 − μ)M + n_g − k_g).
- **For each format:**
  - the point estimate is the mean of its draws;
  - its range runs from the 5th to the 95th percentile;
  - it also gets its chance of beating B0's point and its chance of being best;
  - the raw share is shown beside.
- **Why this prior (measured, section 7.1).** Three choices were measured on the same worlds. With 5 channels per format:
  - a flat belief on log M let the pooling run too strong: ranges caught the true rate only **72%** of the time;
  - the textbook M^(−1/2) caught it **89%** overall but only **69%** for the 4 highest and 4 lowest formats;
  - ours, M^(−3/2), caught **94%** overall and **83%** at the extremes.

  At 50 channels per format the two are within 2 points. Ours overestimates a rare 0.5% rate more (+27% against +20%), so the rare-world threshold allows for it.
- **Edge cases, each tested:**
  - no format with channels: B0 only, with the reason;
  - a format with no channels: "no channels yet", and no estimate;
  - all successes or all failures: the grid still gives sane ranges, and the spread test is skipped with p = 1;
  - inactive formats that have channels are included and marked inactive.
- **Cost:** log-gamma differences come from precomputed running sums of log(a + i), up to the largest n for each grid point. One fit is 3,600 × (number of formats) table lookups, plus the draws: milliseconds.

### 4.4 Does format make any difference? (the spread test)
- **Statistic:** the likelihood ratio between the best grid point overall and the best grid point with log M at its upper bound, where formats share one rate.
- **p-value:** from a **parametric bootstrap**, using the same table method. Every bootstrap replicate reuses the observed data's grid and log tables, so they are built once per request. The prototype does the same, and the agreement test checks it.
  - Each fake dataset draws every format's count from the pooled rate and the real n's, with a fixed seed.
  - The page uses 500 runs; the tests use 100, the prototype's setting (7.1).
  - The textbook formula for a parameter on a boundary is unreliable at 5 channels per format and at rare levels like 100,000 views, so it isn't used.
- **When it runs:** on the headline view only, never on splits.
- **Result:** reported either as "format makes a detectable difference" (p < 0.10) or as "the data can't tell the formats apart", with p shown.

### 4.5 Naming a best format, or none (Q19, Q22)
On the headline view only.
- **The leader** is the format with the highest mean.
- **It is named** when the spread test's p < 0.10, and for **every** other format, at least 90% of draws put the leader above it. Comparing only with the runner-up by mean isn't enough: a lower-ranked format with few channels has a wide range and can beat the leader more often than the runner-up does.
- **Only on the default epoch** (4.7).
- **Not on missing results.** The same leader must still beat every other format at 90% when every format's missing channels are counted as failures (the worst case). Otherwise a format whose low posters lose their results more often would rank higher for that reason alone, and that is a manufactured winner.
- **Otherwise** the page says the data can't tell the formats apart, and names none.
- **Separately,** when every format's upper bound is under the Q22 threshold, the page says no format is a good bet, whatever the ranking.

### 4.6 What would change our minds
- **For every format:** how many more channels, at its current raw rate, its own Jeffreys range would need to shrink to ±5 points. Pooling isn't used here, so a format can't read "0 more channels" just because the model pulled it toward the overall rate.
- **For a named leader:** the smallest number of new channels in that format, all failing, after which the naming rule of 4.5 no longer holds. It loses the name well before its mean drops below the runner-up's, so that is the figure shown.
  - It is recomputed with the grid weights held fixed, and the page says so.
- **When no format is named:** how many channels per format would let a **comparison of two formats** tell a 10-point gap from chance (80% power, 10% level).
  - It uses the unpooled two-proportion formula at B0's rate.
  - It is labelled "to compare two formats", because the test across all formats needs more channels.
  - A test checks it against simulation, within 25%.

### 4.7 Splits
Each split row shows its own n, range and exclusions. Splits never name a best format and never run the spread test.
- **Shorts and long videos (always shown, handoff section 2.4)** appear as two views on the default page:
  - (a) **By the format's own expected length** (`FormatDefinition.ExpectedLength`: Shorts, long, either), covering every channel.
  - (b) **By each channel's own videos.**
    - A channel is Shorts, long-form or mixed by the at-least-half rule on its settled videos' stored `LikelyShort`.
    - An exact half is mixed. Mostly unknown is unknown.
    - A channel with no videos goes in its own "posted nothing" row, so this view keeps every failure too.
- **By level:** 1,000, 10,000 (the headline), 100,000.
- **On-time readings only:** `Late` rows treated as missing, shown beside the headline that counts them (Q9).
- **By posting pace at enrolment** (Q20): under 1, 1 to 3, over 3 uploads per week. The bands are in config.
- **By epoch.** The page defaults to the epoch with the most resolved channels, and shows its n.
- **Age at enrolment** per format, shown as a column.

### 4.8 The labelled-format view (secondary)
- **Agreement per search format.** Its enrolled channels are counted by labelled outcome:
  - same format;
  - another format;
  - `Mixed`;
  - `None`;
  - `TooFewLabels`.

  Agreement is "same format" ÷ every channel with an assigned format, shown with n. Worded as "our tag".
- **A second B1 table grouped by labelled format.** It is marked "only channels with at least 3 labelled videos; channels that posted little can't be in it, so these rates are optimistic".
- **Labels come only from a labeller version whose check passed** (slice 4 plan).
  - On live data, any other gate gives no labelled view, and the page says why.
  - On fixtures, the gate is always `NotOnRealData`, and the view shows under the synthetic banner.

## 5. The results query and endpoint

`GetFormatPredictorResults.Query(Level, Epoch?)` returns `Result<FormatPredictorResultsDto>`, computed on request.
- Nothing new is stored beyond section 2's columns.
- Saving predictions before outcomes belongs to slices 7 and 8 (`FormatPrediction`).

**The loader** reads the active source in three queries:
1. every found channel, with its latest decision label, stratum, times, enrolment figures and coverage row;
2. enrolled channels' window videos, with their day-14 rows and disappearance facts;
3. the active labeller version's labels and its gate.

Funnel counts are grouped in the database where the decision label allows it. A Postgres test seeds 100,000 channels and times the request before the page is wired. Over 36 months the data can reach that size.

**The DTO**, for the chosen epoch and level:
- **Labelling:** `Source: "ours"` on every rate object, and the wording "Our estimate, from our own readings. Not a YouTube figure." (policy-notes 2.4).
- **The funnel,** overall and per format: every group in section 1, plus every outcome and the quitter count from section 3, with the missing count broken down by window videos (1, 2, 3 or more).
- **Rates:** each `RateDto` carries Estimate, Low, High, RawShare, N, Successes, Failures, Quitters, QuitterSuccesses and Exclusions.
  - N is the channels in the rate.
  - Successes plus Failures equals N.
  - Quitters counts the channels among N that posted fewer than 3 uploads.
  - QuitterSuccesses counts the quitters among Successes (Q8), so the reader sees how many successes the literal reading would turn into failures.
  - Exclusions lists every left-out count, by reason.
  - Estimate is the pooled mean, and RawShare is Successes ÷ N, so the two can differ without looking like an error.
- **B0** comes in three ways: the headline; optimistic (quitters left out, Q8); and worst case (missing channels counted as failures, section 3 rule 7).
- **Each B1 row** has the same three `RateDto`s, plus:
  - the chance of beating B0;
  - the chance of being best;
  - the change-our-minds figures;
  - the format's **AI feasibility, work per video and rating status** (handoff 2.3; `FormatDefinition` says these are "Shown beside the odds, never blended into them").
- **Also:** the spread test, the named best format or the reason for none, the "no good bet" flag, the splits, the labelled view, `Synthetic`, and `RetentionNote`.

**File layout.** The handler is split so no file passes 400 lines: `ResultsLoader`, `FunnelBuilder`, `B1Estimator`, `SplitBuilder`, `LabelledViewBuilder`, `BestFormatRule`, `ChangeOurMinds`, and a thin handler.

**Endpoint:** `GET /api/format-predictor/results?level=10000&epoch=2026-11-16`, validated. The level must be configured or stored, and the epoch must be a known boundary or absent.

## 6. The results page (`/format-predictor/results`, Angular)

It answers the handoff's three questions in order:
1. **Which formats have the best odds?**
   - First, one of three verdicts: the named best format; "The data can't tell the formats apart yet"; or "No format is a good bet on this evidence".
   - Then every format, sorted by estimate. Each row has:
     - its range bar, drawn against B0's range;
     - n, failures and quitters, with the quitters counted as successes;
     - the optimistic and worst-case figures beside the headline, each labelled with what it leaves out or counts;
     - AI feasibility and work per video, beside the odds and never blended in.
2. **How sure are we?**
   - One plain sentence per format, for example: "Our estimate: between 4% and 19% of channels like these reach 10,000 views, from 52 channels, 11 of which posted fewer than 3 videos."
   - The spread test.
   - The funnel's missing results, broken down by how many videos the channel posted, beside the worst case.
   - A note that the formats at either end are pulled toward the middle by design.
3. **What would change our minds?** Section 4.6's figures.

**Also on the default page:**
- both Shorts and long views;
- the funnel;
- the epoch and level selectors;
- the age-at-enrolment column;
- the two stated limits from section 1;
- the fixture banner: "Synthetic data: these rates prove the method, not the formats";
- the retention note;
- "our estimate" on every figure.

The funnel, the format table and the labelled view are separate components. Range bars are plain styled elements, so no chart library is needed.

## 7. Proving the code finds the answer

### 7.1 Many seeds, fast (Application, pure)
**Setup.** `PlantedCohort` draws channel counts straight from known per-format rates and feeds the estimator. Each world runs over **200 fixed seeds**.

**The prototype.** The thresholds come from a prototype of this exact method, run before any C# was written: `planning/format-predictor/prototypes/b1_prototype.py`, committed, numpy/scipy, 200 seeds, 4,000 draws, with every fix from review round 3 (the grid widening, the leader-beats-every-format rule). Its measured results:

| World (40 formats) | Measured | Threshold for the C# test |
| --- | --- | --- |
| True rates drawn from Beta(2, 14), 50 channels each | ranges contain the truth 90.3% overall, 81.0% for the 4 highest and 4 lowest formats; mean bias +1.1% | overall 85% to 95%; extremes at least 75%; bias within ±10% |
| Same, 5 channels each | 93.6% overall, 82.6% extremes | overall 85% to 97%; extremes at least 70% |
| Same, **5 to 50 channels per format** (uneven, as real formats will be) | 90.9% overall, 79.5% extremes; overall bias +1.7% | overall 85% to 95%; extremes at least 70% |
| True rates on an even grid from 2% to 30%, 50 each | 89.6% overall, 82.5% extremes; the leader is in the true top 3 in 52% of seeds | overall 85% to 95%; extremes at least 75%; leader in the true top 3 in at least 40% |
| No effect: every rate 10%, 50 each | best format named in 0% of seeds, with the probability rule alone (200 seeds) and with the full rule of 4.5 (60 seeds) | named in at most 5% |
| No effect, 5 each | named in 1%, probability rule alone | named in at most 5% |
| No effect, **5 to 50 each** | named in 0%, probability rule alone | named in at most 5% |
| Rare level: every rate 0.5%, 50 each | coverage 95.0%; mean overestimates by 27% (0.63% against 0.5%) | upper bound above the truth in at least 85%; bias under +40%; named in at most 5% |
| Clear winner: one at 35%, 39 at 10%, 100 each | named best in 91% with the probability rule alone (200 seeds); **88% with the full rule** (60 seeds), the spread test detecting a difference in 95% | full rule: named in at least 75% |

**The spread test (4.4)** was measured separately with `calibrate` mode: 60 seeds per world (seeds 0 to 59), 100 bootstrap runs, the observed grid reused for every replicate, and the full naming rule of 4.5. A false alarm means p < 0.10 when format has no effect.

| World (40 formats) | How often it says formats differ | Full rule names a best | Threshold for the C# test |
| --- | --- | --- | --- |
| No effect, 10%, 50 each | 15% | 0% | differ at most 20%; named at most 5% |
| No effect, 10%, 5 each | 8% | 0% | differ at most 20%; named at most 5% |
| No effect, 10%, 5 to 50 each | 8% | 0% | differ at most 20%; named at most 5% |
| No effect, rare level 0.5%, 50 each | 5% | 0% | differ at most 20%; named at most 5% |
| Rates drawn from Beta(2, 14), 50 each | 100% | 10% | differ at least 90% |
| Same, 5 to 50 each | 100% | 7% | differ at least 90% |
| Same, 5 each | **32%** | 0% | reported, no threshold |
| Clear winner, 100 each | 95% | **88%** | differ at least 85%; named at least 75% |

- **False alarms.** The four no-effect worlds average 9%, against the stated 10%. At 60 seeds a true 10% rate varies by about 4 points either way, so 20% leaves room for a different random generator in C#.
- **Little power with few channels.** With 5 channels per format the test finds real differences only 32% of the time. The page's "can't tell the formats apart" verdict will be common until formats hold more channels, which is the honest answer.
- **The full rule rarely names a best when rates differ only moderately** (7% to 10% in the Beta worlds). That is the 90%-against-every-format bar working as intended: it names a format only when one stands clearly apart.

**Seeds and runs.** Coverage, bias and naming with the probability rule use 200 seeds per world. Anything that runs the spread test uses 60 seeds and 100 bootstrap runs, the prototype's settings. The page itself uses `BootstrapRuns` 500, so a p-value near 0.10 is known to about ±0.013.

**Runtime.** The prototype took about 6 minutes per spread-test world, but it recomputed log-gamma at every grid point. The C# estimator looks values up in precomputed tables instead. One fit is then about 144,000 lookups for 40 formats, and a spread-test world is about 6,000 fits. That estimate is untested, so the first world is timed before the others are added. The budget is under 2 minutes for all of 7.1, single-threaded. If the timing misses it, the seed counts stay and the spread-test worlds move behind the trait below rather than shrinking. Every world carries an xUnit `Slow` trait and runs in the normal suite with the usual capped parallelism. The page's own request, with 500 runs, is timed in 7.2 and must stay under 2 seconds.

### 7.2 One world, full pipeline (Infrastructure)
**The world.** `SyntheticWorldSpec` gains an optional planted success rate per query, with `ExtraQueryProbability` set to 0 so each channel's stratum is the query whose rate it drew. Each channel draws whether it quits (it posts nothing more, or one or two more videos) and whether it succeeds. Its videos' views are then drawn above or below the level, so that the median rule produces that result. Some channels vanish.
- **What the planted rate means.** The discovery video is published before `EnrolledAt`, so it is never a window video. A channel that posts nothing in its window fails by rule 5, and a vanishing channel's later videos count as not reaching. So a planted success **always posts at least one window video and never vanishes during its window**. Quits and vanishes are drawn only among planted failures. The planted rate is then exactly the headline rate the code should recover.
- **Missing readings.** A planted share of day-14 readings is skipped, to exercise Q17 and the worst-case B0.

**The run.** The collector runs whole windows in approved mode on 6 formats, with `StratumTarget` set to 60.

**Assertions,** none of which depend on luck:
- at least 4 of the 6 planted headline rates fall inside their ranges;
- the planted best format, set far ahead of the rest, is named;
- a second world with equal rates names none;
- the worst-case B0 is below the headline B0 by the amount the planted missing readings imply;
- the funnel adds up;
- the format-full count is right.

**Runtime and old worlds.** Runtime is measured before the second world is added. `SyntheticWorld_Slice2WorldsUnchanged` is extended, so that the new settings leave old worlds unchanged.

### 7.3 Labelled-view wiring
A test-only labeller gives each video its channel's planted format, with a fixed 10% noise. `FixtureVideoLabeller` is not changed; its slice 4 tests pin it.

### 7.4 The owner's view of the page
A test-project helper writes the 7.2 world into a throwaway local Postgres container. The API and page run against it locally with no secrets loaded, as in slice 4's browser check. Screenshots go to the owner at the review stop. No demo mode is added to the app.

## 8. Tests (test-first; each new guard is broken once on purpose)

Application:
- **`EnrolmentRules`:**
  - one evaluation, at first sight;
  - the format-full check happens before the history read;
  - a channel with 1 upload is enrolled;
  - the removed rule and status are gone, and the remaining enum numbers are pinned;
  - the view-blindness tripwire, reshaped as section 2 point 5 says and broken once on purpose.
- **`ChannelOutcomeRuleTests`:**
  - every rule in section 3, and their order;
  - exactly one outcome per channel;
  - the quitter flag;
  - removed before day 14, judged by `DueAt` with the metadata gone;
  - a removal after day 14 stays missing;
  - a vanish after the window changes nothing;
  - no coverage row means poorly watched;
  - overdue;
  - an epoch crossing is judged by dates, so a channel that posted nothing is treated the same.
- **`FunnelBuilderTests`:** every group in section 1; the counts add up; the complete-cohort cut-off.
- **Statistics:** `JeffreysTests`, `HierarchicalBetaBinomialTests` (every edge case in 4.3; the table method against direct log-gamma) and the MathNet reference values.
- **`SpreadTestTests`:** equal counts give a large p; a test with all successes or all failures is skipped with p = 1; the result repeats with the same seed.
- **`PlantedCohortTests`:** every world in 7.1, plus the agreement check against the prototype.
- **`BestFormatRuleTests`** (every condition of 4.5, each broken once) and **`ChangeOurMindsTests`** (the leader's figure is where the naming rule stops holding, not where its mean crosses the runner-up's).
- **`GetFormatPredictorResultsTests`** (in-memory):
  - the three ways, with worst case at or below the headline;
  - the missing breakdown by window videos adds up to the missing count;
  - a leader that wins only because its missing channels are left out is not named;
  - the epoch default;
  - the splits;
  - the labelled view is refused on a live version whose check didn't pass, and shown on fixtures;
  - the retention note;
  - every rate carries failures, quitters, quitter successes and exclusions;
  - a quitter whose 2 window videos both pass the level is a success and is counted in QuitterSuccesses;
  - AI feasibility and work per video in every row;
  - no best format outside the headline view.

Infrastructure:
- the planted world in 7.2;
- the migration;
- the split `EnrolmentEvaluator` behaves exactly as before, apart from the rule change;
- Postgres: the loader's queries translate, match the in-memory results, and the 100,000-channel timing.

Api: the endpoint answers and validates.

Web:
- the service call;
- the three verdict sentences: the named best, "can't tell them apart", and "no good bet";
- both Shorts and long views;
- the fixture banner;
- the retention note;
- "our estimate" on every figure.

## 9. Files

New:
- **Application, `Features/FormatPredictor/Results/`:** `ChannelOutcomeRule.cs`, `ChannelOutcome.cs`, `Jeffreys.cs`, `HierarchicalBetaBinomial.cs`, `B1Estimator.cs`, `SpreadTest.cs`, `BestFormatRule.cs`, `ChangeOurMinds.cs`, `FunnelBuilder.cs`, `SplitBuilder.cs`, `LabelledViewBuilder.cs`, `ResultsLoader.cs`, `GetFormatPredictorResults.cs` and its validator, `Dtos/ResultsDtos.cs`.
- **Tests:** as section 8, plus the `PlantedCohort.cs` helper.
- **Infrastructure:**
  - the migration `AddFormatPredictorResults` and its script;
  - the evaluator's split-out classes;
  - `SyntheticWorldSpec`'s planted rates, and the generator's quit and view drawing;
  - the planted-world test, the test labeller and the database helper.
- **Api:** one route.
- **Web:** `features/format-predictor/results/` (model, service, page, funnel, format table, labelled view, specs) and one route.
- **Planning:** `prototypes/b1_prototype.py`.

Changed:
- **How the list below was made, and how it is checked.** A text search on 2026-12-23 for the removed names (`Deferred`, `NextEvaluationAt`, `MinimumUploads`, `NeverReachedMinimumUploads`, `DeferredRecheckDays`, `IsFirstEvaluation`) across `src`, `tests` and `scripts` found 32 files. Old migrations keep their history and aren't changed. The Angular app has no match. A search can miss a use, so the build's first step deletes the enum members and the setting, and the compiler lists every remaining use. Any file it names that isn't below is added.
- **Enrolment:** `EnrolmentRules.cs`, `EnrolmentFacts.cs`, `EnrolmentThresholds.cs`, `EnrolmentRule.cs`, `EnrolmentRejectionLabel.cs`, `RejectionBucket.cs`, `RejectionClassifier.cs`, `EnrolmentEvaluator.cs`, `EnrolmentRunResult.cs` (drops its deferred count), `EnrolmentVerdict.cs` (carries the history count and first upload date for the two new columns; new fields raise no compiler errors, so it is listed by hand).
- **Data model:** `CohortStatus.cs`, `EnrolmentOutcome.cs`, `CohortChannel.cs`, its configuration and the model snapshot.
- **Configuration:** `FormatPredictorEnrolmentOptions.cs`; the settings view and reader; the options and their validator.
  - The new `Results` block holds: `PoorCoverageShare` 0.8, `MissingShareLimit` 0.5, `SpreadTestAlpha` 0.10, `BestFormatProbability` 0.9, `GoodBetThreshold` 0.10, `PaceBands` [1, 3], `Draws` 8,000, and `BootstrapRuns` 500.
- **Status report:** `GetFormatPredictorStatus.cs` and `FormatPredictorStatusDtos.cs` (the deferred count and the `NeverReachedMinimumUploads` bucket go).
- **Tests updated for the removal:** `EnrolmentRulesTests`, `EnrolmentEvaluatorTests`, `EnrolmentViewBlindnessTests`, `GetFormatPredictorStatusHandlerTests`, `StoredEnumValuesTests` (pins the remaining numbers), `DiscoveryStepTests`, `ExistenceSweepStepTests`, `FormatPredictorPersistenceTests`, `RetentionTestData`.
- **Other:** `PBA.Application.csproj` (MathNet.Numerics), `appsettings.json`, `format-predictor.routes.ts`.

No change to publishing, OAuth, existing analytics, or the tables from slices 3 and 4.

## 10. Risks

1. **No real result is possible before slice 6** (see the top of this plan).
2. **The search format blurs real differences** when searches pull in channels that make other formats (Q16's tradeoff). The agreement figure measures this once labels are real.
3. **Quitting is probably undercounted,** because discovery finds frequent posters more easily (section 1). This is stated on the page, and can't be corrected.
4. **Each format's 50 slots now include its quitters,** so fewer channels that kept posting are watched per format. The ranges for "if I keep posting" are wider (Q23's tradeoff).
5. **Little power at 50 channels per format** unless formats really differ. The page then says so, and section 4.6 says how many channels would settle it.
6. **A new package** (MathNet.Numerics), pinned and checked for vulnerabilities.
7. **Prolific uploaders** are shown, not re-weighted (Q20).
8. **No endpoint auth** in the app (pre-existing).

## 11. As built: where the build differs from this plan

- **No live result can resolve without approval.** Derived rows are deleted after 29 days unless `DerivedMetricsApproved` is set, and a channel's result is due 78 days after enrolment (60-day window, 2 days' grace, the day-14 reading, 2 days' tolerance). So without approval the page stays empty on live data. The page's `RetentionNote` says this in plain words. It is a consequence of the slice 1 retention rule, not a change to it.
- **`RateDto.Pooled`** tells the page whether a figure is the pooled B1 mean (a format row in the fit) or a Jeffreys centre (B0, a split cell, or a format with no channels in that way). The page shows "not pooled" beside the latter, so a reader doesn't mistake a raw-looking figure for a pooled one.
- **"No good bet", naming a best format and the spread test apply only to the headline view** (the headline level, late readings counted, on the default epoch). Other levels and epochs show their rates but say why no format is named (`NotHeadlineView`, `NotDefaultEpoch`), so a reader can't shop across views for a verdict. Review found "no good bet" and the spread test checking the level but not the epoch; fixed test-first.
- **"No good bet" wins over a named leader.** If a format clears the naming bar while every format is under the good-bet line, the verdict is "no good bet" and no format is reported as best, so the table can't tag a winner beside it. Found in review; fixed test-first.
- **Fewer than two formats with results** has its own sentence ("nothing to compare yet") instead of "can't tell the formats apart", which would suggest a comparison was made (plan 4.3's "with the reason"). This is the live page until approval. In that case "no good bet" is not said either, however low the lone format is, because Q22 speaks of every format and the rest are untested; and "chance best" is blank, not 100%, because a lone format is best by default, not on evidence. "Chance best" is also blank for a format with no results, not 0%. Found in review round 2; fixed test-first.
- **No figure from no channels.** A Jeffreys centre from zero channels is 50%, so the page shows "no result yet (0 channels)" for any rate with n = 0, including the all-format rate and the band heading. Every figure on the page shows its range, channel count and failures, and what it leaves out, including the other two ways in the format table and in the all-format line. Found in review and the browser check.
- **Formats with no result** fold behind one button in the format table, and rows of zeros are left out of the funnel and labelled view with a line counting them, so the 45 seeded formats don't bury the ones with evidence. A format counts as empty only when no way has a channel: one whose channels are all missing still shows its worst case. With no result anywhere, the format table shows every format at once. Found in the browser check.
- **The epoch before the first boundary** appears in the Period menu only when some channel falls before it. It can't be requested (an absent epoch means the default), so it is disabled unless it is itself the default.
- **No navigation link** to `/format-predictor/results`, as with the slice 4 hand-check page. Reached by its address.
- **7.2 runs on Postgres with a 30-day window** (`ObservationDays` 30, 49 daily passes). The in-memory store slowed as rows grew (5.5 s a pass by day 30); Postgres holds about 3.6 s a pass. The full 60-day window would take about 5 minutes per world; the two worlds together take about 4 to 8 minutes. The outcome rule doesn't depend on the window length.
- **7.2 world start date.** The world starts on 20 Nov 2026, after the last view-count change (16 Nov). A first attempt started in July: every window crossed the 27 Aug change, so every channel was correctly left out and the page showed nothing.
- **The planted winner is 60%,** not a smaller lead. At 45% the draw for seed 5501 realised 23 of 71, and the leader's chance of beating every format was 0.864, under the 0.9 bar: the rule refused to name it, which is correct but would make the test depend on luck.
- **Missing readings are planted by withholding a video's stats,** so the reading is genuinely missing while the video still exists. This exercises Q17's missing rule and the worst case without the video looking deleted.
- **A vanish inside a video's reading window is judged missing, not failed.** With one pass a day, a channel that disappears between day 13 and day 17 of one of its videos leaves that day-14 reading unknowable; the rule then counts the channel as missing, which only the worst case counts as a failure. The planted generator keeps vanishes clear of that span so the planted truth is exact, and a generator test guards it. Found when the equal-rates world counted one planted failure as missing: the channel vanished 13 minutes before its only video reached day 14.
- **The fixture labeller is registered by key** (`LabellingStep.FixtureModel`) so a test can give fixture runs a labeller with a known answer (7.3). Production resolves the same `FixtureVideoLabeller`; it is unchanged and its slice 4 tests pass.
- **The spread test's p** always shows three decimals: the smallest p it can give is 1 / (runs + 1), about 0.002, never 0, and a p just under the 0.10 bar (such as 0.096) must not print as 0.10.
- **7.1 runs over its 2-minute budget.** Timed alone, its 16 worlds take 8 to 27 s each, about 4 min 17 s added up. As planned for that case, the seed counts stay and every world carries the `Slow` trait; none was shrunk.
- **Timings.** The 100,000-channel request on Postgres took 4.0 s (section 5's test; it has no budget in this plan, and live data will be far smaller for years). The 7.2 page request took 0.47 s against the 2-second budget; in the local browser check, against the same world plus the 45 seeded formats, the warm request took 0.96 s.
- **Recorded, not fixed (review, small):**
  - "If the next N channels all fail, we would stop naming it" checks only the 90%-beats-every-format bar, not the worst-case condition of 4.5, so N can be slightly high when missing results are many.
  - The results request is CPU-heavy (three fits and 500 bootstrap runs) and, like every endpoint in the app, has no sign-in or rate limit (Risk 8, older code).

## Notes for later slices

- **Slice 6:**
  - the first live week shows whether coverage reaches Q18's 80%;
  - it shows how many enrolled channels post fewer than 3 videos;
  - it shows how fast formats fill.
- **Slice 7:**
  - save every prediction with a timestamp and model version before its outcome is known, and never edit it (`FormatPrediction`);
  - B1 from this slice is the model that Model A must beat;
  - Model A uses pace and uploads **at enrolment**, which are known before posting, as the handoff requires, plus story type;
  - Q11 is needed for Model B.
- **Slice 8:**
  - score each saved prediction against the owner's channel;
  - measure the likely-Short error rate with `creatorContentType`.
