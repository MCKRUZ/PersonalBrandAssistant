# Format Predictor: implementation plan, slice 5 (B0, B1 and the results page)

Revision 1, 2026-12-23. Not yet reviewed.

This plan extends `claude-plan.md` (slices 0 to 2), `claude-plan-slice-3.md` and `claude-plan-slice-4.md`. Their rules all still hold: synthetic `FIXTURE_` data only, both flags off by default, official API only, every rate with its denominator and range.

**Stacking.** Pull requests #65 (slices 0 to 2), #66 (slice 3) and #67 (slice 4) were open when this was written; the owner said he will merge all three. The branch `format-predictor/slice-5` starts from slice 4's head and is rebased onto `v2-rebuild` once they merge.

## What slice 5 delivers

The handoff's slice table:
- **Delivers:** B0, B1 and a results page.
- **Done when:** every rate shows sample size, range and failures.

The handoff's own words (sections 6 and 7):
- **B0:** "one overall success rate for all channels."
- **B1:** "a success rate per format, pulled toward the overall rate when the sample is small (beta-binomial), with a 90% range."
- "With 50 channels, a true 10% success rate is only known to within about 8 points either way. Show that uncertainty."
- "In slice 5, also generate a synthetic dataset where the true answer is known, and show that the code recovers it. Include one where format has no effect, and show that the code finds nothing."
- "The results page should answer three things: which formats have the best odds, how sure we are, and what we would need to see to change our minds. Label every derived figure as ours, not YouTube's."
- "If the evidence says no format is a good bet, report that. Do not produce a winner because I asked for one."

**What it can't show yet.** Every real result needs live data, which waits for slice 6 and the owner's approval. Until `DerivedMetricsApproved` is true, every stored result row is deleted at 29 days, while a channel's result takes about 78 days to settle (60-day window, 2 days' grace, then 16 days for the last video's day-14 reading). So with the default flags the page never has a settled channel, and must say why instead of showing zeros. The planted-answer tests (section 6) are the proof that the maths works; they run in approved mode, as slice 3's lifecycle tests do.

## Owner decisions

| # | Decision | Status |
| --- | --- | --- |
| Q16 | **Which format a channel counts under.** The headline groups channels by their **search format** (the format whose query first found the channel, `CohortChannel.StratumFormatId`). Every channel has one, it is fixed before any result exists, and quitters count under it. The **labelled format** (slice 4's `ChannelFormatRule`, Q14) is shown beside it, with how often the two agree, and as a second, clearly marked table. | **Owner, 2026-12-23** |
| Q8 | **Quitters.** Every rate is reported two ways: quitters counted as failures (the headline) and quitters left out (the optimistic figure), side by side. | Owner, 2026-12-22 |
| Q9 | **Day-14 reading rule.** On time to 15 days, late to 16, missing after. | Owner, 2026-12-22 |
| Q10 | **The channel's median video.** A channel reaches a level when **at least half** of its settled videos reach it (the upper median). Missing results are left out of the count and shown beside it. A video removed or made private before day 14 counts as not reaching the level. | **Proposed default, still open** |
| Q17 | **Too many missing results.** A channel whose missing results are **more than half** of its window videos has no result. It is counted as "missing", not as a success or a failure. Without this, one settled video out of ten would decide a channel. | **Proposed, owner to confirm** |
| Q18 | **Poorly watched channels.** A channel is poorly watched when its successful uploads checks cover **less than 80%** of the days its window was open. Its result is left out and counted beside every rate. A channel that vanished is never poorly watched: its window closes when it vanishes, and it counts as a failure (slice 3, point 6). | **Proposed, owner to confirm** |
| Q19 | **When the page may name a best format.** Only when the test "does format make any difference?" (section 3.4) says yes at the 10% level. Otherwise the page says the data can't tell the formats apart, and names no winner. | **Proposed, owner to confirm** |
| Q20 | **Prolific uploaders.** Date-ordered search finds channels that post often more easily (`claude-plan.md` risk 3). Slice 5 **shows** the headline rate split by posting pace; it does **not** re-weight. Weighting needs a model of how likely each channel was to be found, which is guesswork before live data. Posting pace is a Model A feature in slice 7. | **Proposed, owner to confirm** |

Q11 (the day-7 tolerance) is needed only by Model B in slice 7 and stays open.

## 1. Who is in the sample

Each rate is over **channels**, never videos. A channel enters the sample in one of three ways, and every way is counted on the page.

1. **Enrolled**: `EnrolledAt` is set, including channels that later vanished (slice 3, point 3).
2. **Quitter, never enrolled**: rejected with `NeverReachedMinimumUploads` (found young, passed 120 days without 3 uploads). `EnrolmentRejectionLabel.Of` already classifies it.
3. Nothing else. Rejections for being too old, over the subscriber cap, hidden subscribers, an unaffordable upload history or a full stratum are **outside** the population. They are counted in the funnel (section 4) so the reader sees how many each rule removed (Q8).

Relevance-ordered discovery was never built (`claude-plan.md`, discovery), so no winner-biased channel exists to exclude. A test pins that only date-ordered runs feed the sample.

## 2. One channel's result (`ChannelOutcomeRule`, pure, Application)

Input: one channel's facts (status, enrolment, coverage record, its window videos' day-14 rows and disappearance facts), the level, and the reading-day settings. Output: one of `Success`, `Failure`, `Quitter`, `Missing`, `PoorlyWatched`, `CrossedViewCountChange`, `StillRunning`, plus the reasons and counts behind it.

Rules, in this order:
1. **Still running.** The channel is enrolled and either its window is still open or one of its window videos has no day-14 row yet (a vanished channel's videos still get their rows from the deadline settle pass). Not counted in any rate; counted as "still running" with the earliest date a result is due.
2. **Quitter, never enrolled.** A failure in the headline, left out of the optimistic figure (Q8).
3. **Poorly watched** (Q18): left out, counted. Never applied to a vanished channel.
4. **No videos in the window.** An enrolled channel that posted nothing: a **quitter**, as in rule 2. If the channel vanished instead, it is a **failure in both figures**: removing the channel is an outcome, not a gap in our data.
5. **Each window video's day-14 row** is classified once, by slice 3 point 8's rule (which already covers videos removed with their channel, because a channel vanish stamps its videos):
   - `OnTime` or `Late`: settled; reached or not by its stored flag for this level;
   - `Missing` with `VanishedAt` set and `AbsentSince` at or before publish + 14 days: **removed or made private before day 14**, settled as not reaching;
   - any other `Missing`: missing.
6. **Too many missing** (Q17): missing.
7. **Crossed a view-count change.** Any counted row has `CrossedEpochChange`, or the counted rows fall in different epochs. Left out of the headline, counted, and shown in its own row (policy-notes 4: never pool across epochs without saying so).
8. Otherwise **success** when at least half of the settled videos reached the level (Q10), else **failure**.

The level is chosen by its value, matched against each row's stored `Level1..3`, so a later change to the configured levels can't silently change what a stored flag means. A row whose stored levels don't include the asked level is "missing" for that level, and the count is shown.

**Epoch of a channel.** The epoch of its counted rows; for a channel with no rows (a quitter), the epoch in force at its `FirstFoundAt`. The page shows one epoch at a time, defaulting to the newest epoch with any resolved channel.

## 3. The estimates (pure, Application, `Features/FormatPredictor/Results/`)

### 3.1 The maths library
B1's 90% range needs the inverse of the beta distribution. The project has no maths package. **Proposed: add `MathNet.Numerics` 5.0.0** (MIT, current release) to `PBA.Application`, after `dotnet list package --vulnerable` (Yellow: announced, then done). Hand-rolling an inverse beta is the alternative; it would need its own reference-value tests and is easy to get subtly wrong in the tails, which is exactly where rare levels like 100,000 views live.

### 3.2 B0
One rate over all resolved channels in the chosen epoch, for the chosen level, two ways (Q8). Point estimate k/n. Range: the 90% Jeffreys interval, `Beta(k + 0.5, n − k + 0.5)` quantiles 0.05 and 0.95. Jeffreys behaves at 0 and at n (both common at the 100,000 level), and it is the same family B1 uses, so the page's ranges are comparable. (Slice 4's label agreement keeps its Wilson interval; it is a different feature and already approved.)

### 3.3 B1 (empirical-Bayes beta-binomial)
Per format g: n_g resolved channels, k_g successes.
- **Shared starting point.** A beta distribution with mean μ and concentration M (a = μM, b = (1 − μ)M). μ is the pooled rate, nudged off 0 and 1 as (K + 0.5)/(N + 1) so it is never degenerate. M is fitted by **maximum beta-binomial marginal likelihood** over formats with n_g > 0, by golden-section search on log M within [log 1, log 100,000]. A large M means "formats look alike, pull hard toward the overall rate"; a small M means "formats differ, trust each format's own data".
- **Edge cases, each with a test:** fewer than 2 formats with n_g > 0 → no B1, B0 only, with the reason shown; all channels failing or all succeeding → M at its upper bound, every format equals the pooled estimate; the search hitting the upper bound → reported as "no detectable spread"; a format with n_g = 0 → listed with "no channels yet" and no estimate.
- **Per format:** posterior `Beta(a + k_g, b + n_g − k_g)`; point = posterior mean; range = its 0.05 and 0.95 quantiles; also the probability that the format's true rate is above B0's point, from the same posterior.
- **Known weakness, stated on the page:** empirical Bayes treats the fitted M as known, so ranges can come out slightly narrow. The coverage test in section 6 measures by how much.

### 3.4 Does format make any difference?
A likelihood-ratio test of "all formats share one rate" (binomial) against the fitted beta-binomial. The spread can't be negative, so the statistic is compared with the standard boundary mixture: p = 0.5 × P(χ²₁ > LR). Reported as "format makes a detectable difference" (p < 0.10) or "the data can't tell the formats apart", with p shown. Only a detectable difference lets the page name a best format (Q19).

### 3.5 What would change our minds
Two figures, both computed, not prose:
- **For every format:** how many more channels, at its current rate, its 90% range needs to shrink to ±5 points.
- **For the leading format (only when one is named):** the smallest number of new channels in that format that, all failing, would drop its estimate below the runner-up's.
When no format is named, the page instead shows **how many channels per format** would let the comparison tell a 10-point gap from chance (80% power at the 10% level), from the standard two-proportion formula around B0's rate: n = (1.645 + 0.842)² × 2p(1 − p) / 0.10². It is an approximation, and says so; the many-seed tests in 6.1 check that it is in the right range.

### 3.6 Splits
Each is one more call of the same functions on a filtered set; every split row shows its own n, range and exclusions:
- by **level**: 1,000, 10,000 (headline), 100,000;
- by **likely Short**: a channel is Shorts, long-form or mixed by the at-least-half rule over its settled videos' stored `LikelyShort`; unknown when most are unknown, and always for quitters;
- **on-time readings only**: the same rules with `Late` rows treated as missing, beside the headline that counts late readings (Q9);
- by **posting pace** (Q20): window videos per week (the count of the channel's `CohortVideo` rows over its open window), in three bands fixed in config: under 1, 1 to 3, over 3 per week. Quitters fall in the lowest band. This is pace **after** enrolment, which partly reflects quitting itself; pace **before** discovery can't be used, because the upload count it needs is a YouTube statistic deleted with its 30-day snapshot (a never-enrolled quitter's snapshot is never refreshed);
- by **epoch** (section 2).

### 3.7 The labelled-format view (secondary)
- **Agreement per search format:** of its channels with a labelled format, the share whose labelled format is the search format, with n. This shows how much the search format blurs the headline (the Q16 tradeoff).
- **A second B1 table grouped by labelled format**, marked "only channels with at least 3 labelled videos; quitters can't be in it, so these rates are optimistic".
- **Labels are used only from a labeller version whose check passed** (slice 4 plan: "Slice 5 must refuse labels from a labeller version whose check has not passed"). On live data a version whose gate isn't `Passed` gives no labelled view, and the page says why. On fixture data the gate is always `NotOnRealData`; the view is shown under the synthetic-data banner, because it proves the wiring, not the labels.

## 4. The results query and endpoint

`GetFormatPredictorResults.Query(Level, Epoch?, Split?)` → `Result<FormatPredictorResultsDto>`, computed on request from stored rows. **Nothing new is stored in slice 5**: no table, no migration. Saving predictions before outcomes is the slice 7 and 8 rule (`FormatPrediction`), noted below.

One loader reads, for the active source: enrolled channels and never-enrolled quitters with their stratum, coverage record, window videos (key rows with disappearance facts), each video's day-14 row, and for the labelled view the active labeller version's labels and gate. Two queries, with no per-channel round trips; a Postgres test proves the queries translate. At the handoff's scale (2,000 channels, about 30,000 videos) that is about 30,000 small rows per request: fine on request, and the page caches nothing.

The DTO carries, for the chosen epoch and level:
- **The funnel:** channels found, rejected per rule, enrolled, vanished, quitters, poorly watched, missing, crossed a view-count change, still running (with the earliest due date), resolved.
- **B0** two ways, each `RateDto(Estimate, Low, High, N, Successes, Exclusions)`, where `Exclusions` lists every left-out count by reason.
- **B1** rows per search format: name, the rate two ways, probability above B0, the two "change our minds" figures; plus the spread test.
- **Best format:** name or null, and the reason when null.
- **Splits** as above, the **labelled view** as above, `Synthetic` (fixture source), `RetentionNote` (when unapproved retention means nothing can settle), and the fixed wording strings: "Our estimate, from our own readings. Not a YouTube figure."

Endpoint: `GET /api/format-predictor/results?level=10000&epoch=2026-11-16&split=likelyShort`, validated (level must be a configured or stored level; epoch must be a known boundary or absent).

## 5. The results page (`/format-predictor/results`, Angular)

It answers the handoff's three questions in that order:
1. **Which formats have the best odds?** The best format by name, or the sentence "The data can't tell the formats apart yet", with the spread test's p. Then every format sorted by estimate, each row with its range drawn as a bar against B0's range, n, successes and its exclusions. The optimistic figure sits beside the headline in every row.
2. **How sure are we?** The ranges, the sample sizes, and one plain sentence per format: "Between 4% and 19% of channels like these reach 10,000 views, from 52 channels."
3. **What would change our minds?** Section 3.5's figures per row.

Also: the funnel, the split selector, the epoch and level selectors, the labelled-view tab, the fixture banner ("Synthetic data: these rates prove the method, not the formats"), the retention note, and "our estimate" wording on every figure. No chart library: the range bars are plain styled elements, which stay readable and accessible.

## 6. Proving the code finds the answer (the handoff's planted-answer test)

**6.1 Fast, many seeds (Application, pure).** `PlantedCohort` draws channel outcomes straight from known per-format rates (no database), and feeds them to B0 and B1. Each world runs over **200 fixed seeds**, so a pass can't be one lucky draw. Thresholds are set here, before any code runs:
- **Recovery:** 40 formats, 50 channels each, true rates spread 2% to 30%. Across all seeds and formats, the 90% ranges contain the true rate **85% to 95%** of the time. The spread test detects a difference in **at least 95%** of seeds.
- **No effect:** 40 formats, 50 channels each, every true rate 10%. The spread test claims a difference in **at most 15%** of seeds (10% expected), and when it doesn't, no best format is named. The fitted M sits at or near its upper bound in most seeds, so B1 rows collapse to B0.
- **Small samples:** 40 formats, 5 channels each. Ranges are wide, estimates pulled toward B0, coverage still within 85% to 95%.
- **Rare level:** true rates around 0.5%, mostly zero successes: no crash, sane ranges, no best format.

**6.2 Slow, one world (Infrastructure, full pipeline).** `SyntheticWorldSpec` gains an optional per-query planted success rate. A channel draws its success once; its videos' views are then drawn above or below the level so that the median rule produces that success. The collector runs a whole window in approved mode on a small world (6 formats × 60 channels), and the results query must put every planted rate inside its range and name the planted best format. A second world with equal rates must name none. A slice 2 test (`SyntheticWorld_Slice2WorldsUnchanged`) already pins that old worlds don't change when the spec gains a setting; it is extended.

**6.3 Labelled-view wiring.** A test-only labeller assigns each video its channel's planted format (with a fixed 10% noise), so the labelled view has data. `FixtureVideoLabeller` is not changed; its slice 4 tests pin it.

## 7. Tests (test-first; each new guard is broken once on purpose)

Application:
- `ChannelOutcomeRuleTests`: every rule in section 2, one test each, including the order; a removed-before-day-14 video counts as not reaching; a removal after day 14 stays missing; a vanished channel is never poorly watched; the level is matched by stored value.
- `JeffreysIntervalTests` and `BetaBinomialTests` against reference values computed independently (published values or a spreadsheet, recorded in the test); every edge case in 3.3.
- `SpreadTestTests`: the boundary mixture; equal rates give p near 1.
- `PlantedCohortTests`: the four worlds in 6.1.
- `ChangeOurMindsTests`: both figures on hand-checked cases.
- `GetFormatPredictorResultsTests` (in-memory): the funnel adds up; quitters two ways; epoch default; splits; labelled view refused on a live version that didn't pass, shown on fixtures; retention note when unapproved; every rate carries its exclusions; no best format when the spread test fails.

Infrastructure:
- The planted world in 6.2 (approved mode, both worlds).
- Postgres: the loader's two queries translate and return the same as in-memory.

Api: the endpoint answers and validates. Web: the service call; the page shows a named best format, the "can't tell them apart" sentence, the fixture banner, the retention note; every figure carries "our estimate".

## 8. Files

New, Application `Features/FormatPredictor/Results/`: `ChannelOutcomeRule.cs`, `ChannelOutcome.cs`, `JeffreysInterval.cs`, `BetaBinomialPooling.cs`, `SpreadTest.cs`, `ChangeOurMinds.cs`, `PostingPace.cs`, `ResultsLoader.cs`, `GetFormatPredictorResults.cs` and validator, `Dtos/ResultsDtos.cs`. Tests: as section 7, plus `PlantedCohort.cs` (test helper). Infrastructure: `SyntheticWorldSpec` (planted rates), the generator's view drawing, the planted-world test and test labeller. Api: one route in `FormatPredictorEndpoints.cs`. Web: `features/format-predictor/results/` (model, service, page, row component, specs) and one route.

Changed (additive): `PBA.Application.csproj` (MathNet.Numerics), `FormatPredictorSettingsView` and reader (levels, pace bands, coverage threshold), options and validator (`Results` block: `PoorCoverageThreshold` 0.8, `PaceBands` [1, 3], `MissingShareLimit` 0.5, `SpreadTestAlpha` 0.10), `appsettings.json`, `format-predictor.routes.ts`.

No change to publishing, OAuth, existing analytics, the collector's steps, or any slice 1 to 4 table.

## 9. Risks

1. **No real result is possible before slice 6** (top of this plan). The page says so.
2. **The search format blurs real differences** if searches pull in channels making other formats (the owner's Q16 tradeoff). The agreement figure in 3.7 measures it once labels are real.
3. **Empirical-Bayes ranges run slightly narrow** (3.3). The coverage test measures it; if coverage on the small-sample world falls under 85%, the fallback is to widen by integrating over M on a grid, decided at the review stop, not quietly.
4. **The spread test has little power with 50 channels per format** unless formats really differ a lot. The page then says it can't tell them apart, which is the honest answer the handoff asks for, and 3.5 says how many channels would settle it.
5. **A new package** (MathNet.Numerics). Pinned to 5.0.0; vulnerability check before adding.
6. **Prolific uploaders** are over-sampled and not re-weighted (Q20). Shown by the pace split.
7. **No endpoint auth** in the app (pre-existing).

## Notes for later slices

- **Slice 6:** the first live week shows whether coverage reaches the 80% threshold (Q18) in practice.
- **Slice 7:** save every prediction with a timestamp and model version before the outcome is known, never edited (`FormatPrediction`); B1 from this slice is the model A must beat; Model A uses posting pace and story type; Q11 is needed for Model B.
- **Slice 8:** score each saved prediction against the owner's channel; measure the likely-Short error rate with `creatorContentType`.
