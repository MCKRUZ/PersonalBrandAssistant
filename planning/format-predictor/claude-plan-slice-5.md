# Format Predictor: implementation plan, slice 5 (B0, B1 and the results page)

Revision 2, 2026-12-23. Revision 2 folds in review round 1 (verdict "not ready": 9 data findings, 6 statistics findings, 6 requirement findings, plus nits); `claude-integration-notes-slice-5.md` lists each and what changed.

This plan extends `claude-plan.md` (slices 0 to 2), `claude-plan-slice-3.md` and `claude-plan-slice-4.md`. Their rules all still hold: synthetic `FIXTURE_` data only, both flags off by default, official API only, every rate with its denominator and range.

**Stacking.** Pull requests #65 (slices 0 to 2), #66 (slice 3) and #67 (slice 4) were open when this was written; the owner said he will merge all three. The branch `format-predictor/slice-5` starts from slice 4's head and is rebased onto `v2-rebuild` once they merge.

## What slice 5 delivers

The handoff's slice table:
- **Delivers:** B0, B1 and a results page.
- **Done when:** every rate shows sample size, range and failures.

The handoff's own words:
- The question (section 1): "If I start a new channel in format X today, what is the chance its typical video passes 10,000 views, and how sure are we?"
- Section 2: every rate shows its denominator, including failed channels; "can AI make this" and "work per video" beside the probability, never blended in; "Always report Shorts and long videos separately"; a range and the sample size with every number.
- **B0:** "one overall success rate for all channels." **B1:** "a success rate per format, pulled toward the overall rate when the sample is small (beta-binomial), with a 90% range."
- "With 50 channels, a true 10% success rate is only known to within about 8 points either way. Show that uncertainty."
- "In slice 5, also generate a synthetic dataset where the true answer is known, and show that the code recovers it. Include one where format has no effect, and show that the code finds nothing."
- "The results page should answer three things: which formats have the best odds, how sure we are, and what we would need to see to change our minds. Label every derived figure as ours, not YouTube's."
- "If the evidence says no format is a good bet, report that. Do not produce a winner because I asked for one."

**What it can't show yet.** Every real result needs live data, which waits for slice 6 and the owner's approval. Until `DerivedMetricsApproved` is true, every stored result row is deleted at 29 days, while an enrolled channel's result takes about 78 days and a quitter's up to 120. So with the default flags the page never has a resolved channel, and says why instead of showing zeros. The planted-answer tests (section 7) prove the maths; they run in approved mode, as slice 3's lifecycle tests do. The owner sees the page with data through screenshots of a planted world loaded into a throwaway database (section 7.4).

## Owner decisions

| # | Decision | Status |
| --- | --- | --- |
| Q16 | **Which format a channel counts under.** The headline groups channels by their **search format** (`CohortChannel.StratumFormatId`). The **labelled format** (Q14) is shown beside it, with how often the two agree, and as a second, clearly marked table. | **Owner, 2026-12-23** |
| Q21 | **Young channels waiting when a format fills.** Keep following them, weekly, only to learn whether they reach 3 videos or quit. They are never tracked or labelled. About 1 to 2 quota units per channel per week from the Shared budget. Changes slice 2's enrolment code (section 2). | **Owner, 2026-12-23** |
| Q8 | **Quitters.** Every rate two ways: quitters counted as failures (the headline) and quitters left out (the optimistic figure). | Owner, 2026-12-22 |
| Q9 | **Day-14 reading rule.** On time to 15 days, late to 16, missing after. | Owner, 2026-12-22 |
| Q10 | **The channel's median video.** A channel reaches a level when **at least half** of its settled videos reach it. Missing results are left out and shown beside it. A video removed or made private before day 14 counts as not reaching. | **Proposed default, still open** |
| Q17 | **Too many missing results.** A channel whose missing results are **more than half** of its window videos has no result; it is counted as "missing". | **Proposed, owner to confirm** |
| Q18 | **Poorly watched channels.** Successful uploads checks cover **less than 80%** of the days its window was open (from `EnrolledAt`). No coverage row at all counts as no checks. Left out, counted beside every rate. Never applied to a channel that vanished during its window. | **Proposed, owner to confirm** |
| Q19 | **When the page names a best format.** Only on the pre-set headline view (10,000 views, quitters as failures, search format, all lengths), only when the spread test (4.4) says formats differ at the 10% level, **and** only when the leader beats the runner-up with at least 90% probability. Splits and other views never name one. | **Proposed, owner to confirm** |
| Q20 | **Posting pace.** Slice 5 shows the headline split by posting pace **at discovery** and does not re-weight. Slice 2's enrolment stores that pace as our derived figure on the channel (section 2). | **Proposed, owner to confirm** |
| Q22 | **"No format is a good bet."** The page says so when **every** format's headline upper bound is below **10%**: even the optimistic end of every range is worse than 1 channel in 10. The threshold is a setting. | **Proposed, owner to confirm** |

Q11 (the day-7 tolerance) is needed only by Model B in slice 7 and stays open.

## 1. Who is in the sample, and how a rate is built from two parts

Each rate is over **channels**, never videos. Every channel found by a date-ordered search lands in one of these groups. The funnel (section 5) shows every group, per format and overall.

| Group | Meaning | Role |
| --- | --- | --- |
| Out of scope | Too old at first sight, over the subscriber cap at first sight, hidden subscribers, unaffordable upload history, age unknown | Counted per rule (Q8: show what each rule removed); never in a rate |
| Vanished before evaluation | A candidate that disappeared before its first evaluation; its age is unknown | Counted only |
| Still deciding | Candidate or deferred, fate not known yet | Counted as still running |
| **Quitter** | Never reached 3 uploads by 120 days, or vanished while deferred (Q21 and review D2) | A pre-enrolment failure |
| **Reached 3, format full** | Reached 3 uploads after its format filled (Q21); never tracked | A pre-enrolment non-quitter whose views we never saw |
| **Enrolled** | `EnrolledAt` set, including channels that later vanished | Tracked; resolves to success, failure, or a left-out reason (section 3) |

A format's slots can fill before its waiting channels resolve, so the channels that reached 3 uploads split into two groups: enrolled ones, whose views we watched, and "full" ones, whose views we never saw. A single count of "successes over channels" would have to guess the full ones. So every rate is built from **two parts**, each estimated from the channels that inform it:

- **q, the chance a young channel quits before 3 uploads**: quitters ÷ (quitters + every channel that reached 3, enrolled or full). It needs no views, so it is pooled across view-count epochs.
- **s, the chance an enrolled channel succeeds**: successes ÷ resolved enrolled channels, in one epoch. In the headline, an enrolled channel that posted nothing in its window is a failure; in the optimistic figure it is left out (Q8).

**Headline = (1 − q) × s. Optimistic = s with window quitters left out.** This is the handoff's "chance a channel I start reaches 10,000 views", with quitting counted, and it assumes the full channels would have done as well as the enrolled ones that also reached 3. That holds because slots fill first-come-first-served by found time, not by anything a channel did (`claude-plan.md`, enrolment). The page states the assumption.

**Complete cohorts only.** A quitter takes up to 120 days to show itself, while a channel that reaches 3 uploads shows itself early. So a snapshot taken while channels are still deciding would undercount quitting. q uses only channels **found at least 120 days ago**: by then every one of them has resolved. Likewise s uses only channels **enrolled at least 78 days ago** (60-day window, 2 days' grace, 16 days for the last day-14 reading); an enrolled channel past that and still unresolved is shown as **overdue**, not dropped. Younger channels count as still running.

The only discovery order ever built is date order (`Discovery_AlwaysDateOrder` pins it), so no winner-biased channel exists to exclude.

## 2. Changes to slice 2's enrolment (Q21, Q20)

1. **"Format full" no longer short-circuits.** Today `EnrolmentRules.CheapRules` checks stratum capacity with the other cheap rules, so a deferred channel in a full format is rejected `StratumFull` before age and minimum uploads are looked at. Capacity moves to the **end**: it is checked only for a channel that passes every other rule. A channel that fails it is rejected with a new label `ReachedMinimumFormatFull` (it reached 3 uploads, the format was full). A channel still under 3 uploads in a full format stays `Deferred` and keeps its weekly re-check. It ends in one of three ways: `ReachedMinimumFormatFull` once it reaches 3 uploads, `NeverReachedMinimumUploads` at 120 days, or vanished (a quitter).
   - Discovery already stops searching a full format (`DiscoveryPlanner` skips it), so this only follows channels found before the fill.
   - Cost: one upload-history page (1 unit) plus a share of a `channels.list` call per waiting channel per week.
   - Two existing slice 2 tests change their expected rejection label; a new test proves a deferred channel in a full format still becomes a quitter, and that the twin-world view-blindness test still passes.
2. **Pace at discovery is stored.** `CohortChannel.UploadsPerWeekAtFirstEvaluation` (nullable double): public uploads at the first evaluation ÷ weeks since the first upload (or since account creation when the history wasn't read), set once by enrolment. It is our derived figure, on the Derived clock like the rest of the row, so it outlives the 30-day snapshot it came from only under approval. Migration `AddFormatPredictorResults` and `scripts/migrate-add-format-predictor-results.sql` (idempotent, not applied). Older rows stay null and count as "pace unknown".

No other collector step changes.

## 3. One enrolled channel's result (`ChannelOutcomeRule`, pure, Application)

Input: the channel's facts, the level, and the reading-day settings. Output: `Success`, `Failure`, `WindowQuitter`, `Missing`, `PoorlyWatched`, `CrossedViewCountChange`, `Overdue` or `StillRunning`, with the counts behind it. Rules in this order; a test proves every channel lands in exactly one:

1. **Still running / overdue.** Enrolled less than 78 days ago: still running. Older, but the window hasn't closed or a window video has no day-14 row: overdue.
2. **Vanished during the window** means `Status == Vanished` and the window closed before `EnrolledAt + ObservationDays + UploadsGraceDays` (a vanish closes the window early: `ChannelVanishRule` sets `WindowClosedAt`). A vanish after the window is ignored, so a later vanish can't change a stored result.
3. **Poorly watched** (Q18), unless vanished during the window. The window end is the earlier of `WindowClosedAt` and `EnrolledAt + 62 days`.
4. **No videos in the window:** a **window quitter** (a failure in the headline, left out of the optimistic figure); if the channel vanished during the window, a **failure in both**, because removing the channel is an outcome.
5. **Each window video's day-14 row**, by slice 3 point 8's rule:
   - `OnTime` or `Late`: settled; reached or not by its stored flag for this level;
   - `Missing` with `VanishedAt` set and `AbsentSince` at or before the row's **`DueAt`**: removed or made private before day 14, settled as not reaching. `DueAt` is used because a vanished video's metadata, publish time included, is deleted at once; a test runs with the metadata gone;
   - any other `Missing`: missing.
6. **Too many missing** (Q17): missing.
7. **Crossed a view-count change:** any counted row has `CrossedEpochChange`, or the counted rows fall in different epochs. Left out of s, counted. Because q uses no views, quitters are never split by epoch, so the two groups can't be pushed apart at a boundary.
8. Otherwise **success** when at least half of the settled videos reached the level (Q10), else **failure**.

The level is matched by value against each row's stored `Level1..3`; a row without the asked level is missing for that level, counted. A channel's epoch is its counted rows' epoch. The page defaults to the epoch with the **most** resolved channels and shows its n.

## 4. The estimates (pure, Application, `Features/FormatPredictor/Results/`)

### 4.1 The maths library
**Add `MathNet.Numerics` 5.0.0** (MIT; the newest listed release on 2026-12-23) to `PBA.Application`, after `dotnet list package --vulnerable` (Yellow: announced, then done). Used for `Beta` sampling, `Beta.CDF`/`InvCDF`, and log-gamma. Reference-value tests first, including a = 0.5 and very large b, where inverse-beta routines can fail to converge. `FormatPredictorArchitectureTests` bars only the OAuth client and the Google SDK, so the package is allowed (read 2026-12-23).

### 4.2 B0
q and s each get a Jeffreys posterior, `Beta(k + 0.5, n − k + 0.5)`; at k = 0 the lower bound is 0, at k = n the upper bound is 1 (Brown, Cai and DasGupta). The headline (1 − q) × s and its 90% range come from **8,000 paired draws** of the two posteriors with a fixed seed, so a page reload shows the same numbers. Each part's own rate and range are shown too.

### 4.3 B1: a fully pooled two-part model
For each part separately (q by format, s by format), a hierarchical beta-binomial:
- each format's rate ~ Beta(μM, (1 − μ)M); weak starting beliefs: μ ~ Beta(0.5, 0.5), log M uniform on [log 1, log 100,000];
- the pair (μ, log M) is integrated over a **fixed 60 × 60 grid**, weighted by the beta-binomial likelihood of all formats' counts. This replaces revision 1's single best-fit (μ, M), which made ranges far too narrow: with the fit at its upper bound a 50-channel format showed about ±0.2 points instead of the ±8 the handoff expects;
- draws: pick a grid point by its weight, then draw each format's rate from Beta(μM + k_g, (1 − μ)M + n_g − k_g). 8,000 draws, fixed seed. For each format: the headline is the draws of (1 − q_g) × s_g; the point estimate is their mean and the range their 5th and 95th percentiles. The same draws give each format's chance of beating B0's point and its chance of being the best.
- **Edge cases, each tested:** no format with channels: B0 only, with the reason; a format with no channels: "no channels yet", no estimate; all successes or all failures in a part: the grid still works (the starting beliefs keep μ off 0 and 1), and the spread test is skipped for that part with p = 1; inactive formats with channels are included and marked inactive.
- Cost: 3,600 grid points × 40 formats of log-gamma sums per part, plus 8,000 draws: milliseconds.

### 4.4 Does format make any difference? (the spread test)
For each part, the statistic is the likelihood ratio of "every format shares one rate" against "formats spread" (best grid point over log M against log M at its upper bound, with μ at its best value in each). The test statistic is the sum over the two parts. The p-value comes from a **parametric bootstrap**: 500 fake datasets under "no spread" (each format's counts drawn with the pooled q and s and the real n's), fixed seed. A bootstrap is used instead of the textbook boundary formula because that formula is unreliable at 5 channels per format and at rare levels like 100,000 views. A part with all successes or all failures adds 0. Reported as "format makes a detectable difference" (p < 0.10) or "the data can't tell the formats apart", with p shown.

### 4.5 Naming a best format, or none (Q19, Q22)
On the headline view only. The leader is the format with the highest mean. It is named when the spread test's p < 0.10 **and** at least 90% of draws put the leader above the runner-up. Otherwise the page says the data can't tell the formats apart and names none. Separately, when every format's upper bound is under the Q22 threshold, the page says no format is a good bet, whatever the ranking.

### 4.6 What would change our minds
- **For every format:** how many more channels, at its current raw rate, its own Jeffreys range would need to shrink to ±5 points. Pooling isn't used here, so a format can't read "0 more channels" just because the model pulled it toward the overall rate.
- **For a named leader:** the smallest number of new enrolled channels in that format that, all failing, would drop its mean below the runner-up's, with the grid weights held fixed (stated on the page).
- **When no format is named:** how many channels per format would let a **comparison of two formats** tell a 10-point gap from chance (80% power, 10% level), from the unpooled two-proportion formula at B0's rate. Labelled "to compare two formats", because the spread test across all formats needs more. A test checks it against simulation within 25%.

### 4.7 Splits
Each split row shows its own n, range and exclusions; splits never name a best format.
- **Shorts and long videos (always shown, handoff section 2.4):** two views on the default page. (a) By the format's own expected length (`FormatDefinition.ExpectedLength`: Shorts, long, either), which keeps quitters in. (b) By each enrolled channel's own videos (Shorts, long-form, or mixed by the at-least-half rule on settled videos' stored `LikelyShort`; an exact half is mixed; mostly unknown is unknown), for s only and combined with the format's q, marked "from each channel's own videos".
- **By level:** 1,000, 10,000 (headline), 100,000.
- **On-time readings only:** `Late` rows treated as missing, beside the headline that counts them (Q9).
- **By posting pace at discovery** (Q20): under 1, 1 to 3, over 3 uploads per week, plus unknown; bands in config.
- **By epoch** (section 3).
- **Age at discovery** per format, shown beside q, because a channel found older has less time left to reach 3 uploads.

### 4.8 The labelled-format view (secondary)
- **Agreement per search format:** of its enrolled channels, how many have each labelled outcome: same format, another format, `Mixed`, `None`, `TooFewLabels`; agreement = same ÷ (all with an assigned format), with n. Worded as "our tag".
- **A second table of s by labelled format**, marked "only channels with at least 3 labelled videos, and quitting can't be included, so these rates are optimistic". It uses s only, because q has no labels.
- **Labels only from a labeller version whose check passed** (slice 4 plan). On live data, any other gate gives no labelled view and the page says why. On fixtures the gate is always `NotOnRealData`; the view shows under the synthetic banner.

## 5. The results query and endpoint

`GetFormatPredictorResults.Query(Level, Epoch?)` → `Result<FormatPredictorResultsDto>`, computed on request. Nothing new is stored beyond section 2's column. Saving predictions before outcomes is slices 7 and 8 (`FormatPrediction`).

The loader reads the active source in three queries: channels with their latest decision outcome and label, stratum, found and enrolment times, pace and coverage row; enrolled channels' window videos with their day-14 rows and disappearance facts; and the active labeller version's labels and gate. Funnel counts are grouped in the database where the decision label allows it; the latest decision's reasons (jsonb) are classified in memory only for channels whose group depends on them. Over 36 months that can reach about 100,000 channels: still one request of a few seconds at most, measured by a Postgres test with 100,000 seeded rows before the page is wired.

The DTO, for the chosen epoch and level:
- `Source: "ours"` on every rate object, and the wording "Our estimate, from our own readings. Not a YouTube figure." (policy-notes 2.4);
- **the funnel**, overall and per format: every group in section 1 and every reason in section 3, so failures are counts, not something left to infer;
- **B0 and each B1 row:** `RateDto(Estimate, Low, High, N, Successes, Failures, Quitters, Exclusions)` for the headline and the optimistic figure, q and s each with their own `RateDto`, the chance of beating B0, the chance of being best, the change-our-minds figures, and the format's **AI feasibility, work per video and rating status** (handoff 2.3; `FormatDefinition`: "Shown beside the odds, never blended into them");
- the spread test, the named best format or the reason for none, the "no good bet" flag, the splits, the labelled view, `Synthetic`, and `RetentionNote`.

The handler is split so no file passes 400 lines: `ResultsLoader`, `FunnelBuilder`, `TwoPartEstimator`, `SplitBuilder`, `LabelledViewBuilder`, `BestFormatRule`, `ChangeOurMinds`, and a thin handler.

Endpoint: `GET /api/format-predictor/results?level=10000&epoch=2026-11-16`, validated (level must be configured or stored; epoch a known boundary or absent).

## 6. The results page (`/format-predictor/results`, Angular)

It answers the handoff's three questions in order:
1. **Which formats have the best odds?** The named best format, or "The data can't tell the formats apart yet", or "No format is a good bet on this evidence". Then every format sorted by estimate: range bar against B0's range, n, failures and quitters, the optimistic figure beside the headline, and AI feasibility and work per video beside, never blended in.
2. **How sure are we?** One plain sentence per format, for example "Between 4% and 19% of channels like these reach 10,000 views, from 52 channels, 11 of which quit", plus the spread test.
3. **What would change our minds?** Section 4.6's figures.

Also on the default page: both Shorts/long views, the funnel, epoch and level selectors, the age-at-discovery column, the assumption behind the two parts, the fixture banner ("Synthetic data: these rates prove the method, not the formats"), the retention note, and "our estimate" on every figure. Separate components for the funnel, the format table and the labelled view. Range bars are plain styled elements, so no chart library.

## 7. Proving the code finds the answer

**7.1 Many seeds, fast (Application, pure).** `PlantedCohort` draws counts for both parts straight from known per-format rates and feeds the estimator. Each world runs **200 fixed seeds**. Thresholds set now, before code:
- **Recovery:** 40 formats, 50 enrolled and the matching young channels each; s on an even grid from 2% to 30%, q on an even grid from 10% to 50%, shuffled independently. The 90% ranges of the headline cover the true (1 − q) × s **85% to 95%** of the time overall, and **at least 75%** for the top 4 and bottom 4 formats. The spread test detects a difference in **at least 95%** of seeds.
- **No effect:** 40 formats, every true s 10% and q 30%. A difference claimed in **at most 15%** of seeds (10% expected); a best format named in **at most 5%**; headline coverage of the true 7% within **85% to 95%**.
- **Small samples:** 5 channels per format, same rates as recovery: coverage within 80% to 95%, false detection under the no-effect rates at most 15%.
- **Rare level:** every true s 0.5%, so most formats have no successes: no crash; every range within [0, 1] with its upper bound above the true rate in at least 85% of cases; no best format named in more than 5% of seeds.
- **Clear winner:** one format at s 35% against the rest at 10%, 100 enrolled each: named best in at least 80% of seeds.
- The two-format power figure in 4.6 against simulation, within 25%.

**7.2 One world, full pipeline (Infrastructure).** `SyntheticWorldSpec` gains an optional per-query planted s and q, and `ExtraQueryProbability` is set to 0 in this world so each channel's stratum is the query whose rates it drew. A channel draws whether it quits (it then uploads fewer than 3 videos) and whether it succeeds; its videos' views are drawn above or below the level so that the median rule produces that result. Some channels vanish. The collector runs whole windows in approved mode on 6 formats, with `StratumTarget` set to 60 and enough young channels per format that some formats fill while channels are still waiting (Q21). Assertions that don't depend on luck: at least 4 of 6 planted headline rates inside their ranges; the planted best format, set far ahead, is named; a second world with equal rates names none; the funnel adds up. Runtime is measured before the second world is added. `SyntheticWorld_Slice2WorldsUnchanged` is extended so the new settings leave old worlds unchanged.

**7.3 Labelled-view wiring.** A test-only labeller gives each video its channel's planted format with a fixed 10% noise. `FixtureVideoLabeller` is not changed; its slice 4 tests pin it.

**7.4 The owner's view of the page.** A test-project helper writes the 7.2 world into a throwaway local Postgres container. The API and page run against it locally with no secrets loaded, as in slice 4's browser check, and the screenshots go to the owner at the review stop. No demo mode is added to the app.

## 8. Tests (test-first; each new guard is broken once on purpose)

Application:
- `EnrolmentRules`: capacity checked last; a deferred channel in a full format becomes a quitter or `ReachedMinimumFormatFull`; the view-blindness tripwire unchanged.
- `ChannelOutcomeRuleTests`: every rule in section 3 and their order; exactly one outcome per channel; removed-before-day-14 by `DueAt` with metadata gone; a removal after day 14 stays missing; a vanish after the window changes nothing; no coverage row means poorly watched; overdue.
- `FunnelBuilderTests`: every group in section 1; it adds up with deferred and candidate channels present; complete-cohort cut-offs for q and s.
- `JeffreysTests`, `HierarchicalBetaBinomialTests` and the MathNet reference values; every edge case in 4.3.
- `SpreadTestTests`: equal counts give a large p; a skipped part adds 0; the bootstrap is repeatable with its seed.
- `PlantedCohortTests`: every world in 7.1.
- `BestFormatRuleTests`, `ChangeOurMindsTests`.
- `GetFormatPredictorResultsTests` (in-memory): the two ways; epoch default; splits; the labelled view refused on a live version that didn't pass and shown on fixtures; the retention note; every rate carries failures, quitters and exclusions; AI feasibility and work per video in every row; no best format outside the headline view.

Infrastructure: the planted world in 7.2; the migration; Postgres: the loader's queries translate, match in-memory, and the 100,000-channel timing.

Api: the endpoint answers and validates. Web: the service call; the named best, "can't tell them apart" and "no good bet" sentences; both Shorts/long views; the fixture banner; the retention note; "our estimate" on every figure.

## 9. Files

New, Application `Features/FormatPredictor/Results/`: `ChannelOutcomeRule.cs`, `ChannelOutcome.cs`, `Jeffreys.cs`, `HierarchicalBetaBinomial.cs`, `TwoPartEstimator.cs`, `SpreadTest.cs`, `BestFormatRule.cs`, `ChangeOurMinds.cs`, `FunnelBuilder.cs`, `SplitBuilder.cs`, `LabelledViewBuilder.cs`, `ResultsLoader.cs`, `GetFormatPredictorResults.cs` and validator, `Dtos/ResultsDtos.cs`. Tests as section 8, plus `PlantedCohort.cs`. Infrastructure: migration `AddFormatPredictorResults` and its script; `SyntheticWorldSpec` planted rates and the generator's quit and view drawing; the planted-world test, test labeller and database helper. Api: one route. Web: `features/format-predictor/results/` (model, service, page, funnel, format table, labelled view, specs) and one route.

Changed: `EnrolmentRules.cs`, `EnrolmentRejectionLabel.cs`, `EnrolmentEvaluator.cs` (pace, capacity last), `CohortChannel.cs`, its configuration and the model snapshot, `PBA.Application.csproj` (MathNet.Numerics), settings view and reader, options and validator (`Results` block: `PoorCoverageShare` 0.8, `MissingShareLimit` 0.5, `SpreadTestAlpha` 0.10, `BestFormatProbability` 0.9, `GoodBetThreshold` 0.10, `PaceBands` [1, 3], `Draws` 8,000, `BootstrapRuns` 500), `appsettings.json`, `format-predictor.routes.ts`, the status report's rejection buckets (new label).

No change to publishing, OAuth, existing analytics, or slice 3 and 4 tables.

## 10. Risks

1. **No real result before slice 6** (top of this plan).
2. **The search format blurs real differences** when searches pull in channels making other formats (Q16's tradeoff). The agreement figure measures it once labels are real.
3. **The two-part estimate assumes full channels would have done like enrolled ones.** First-come-first-served filling supports it; the page states it.
4. **Little power at 50 channels per format** unless formats differ a lot. The page then says so, and 4.6 says how many channels would settle it.
5. **A new package** (MathNet.Numerics), pinned, vulnerability-checked.
6. **Prolific uploaders** are over-sampled and not re-weighted (Q20); the pace split shows it.
7. **More enrolment quota** for following waiting channels (Q21), bounded because discovery stops in full formats.
8. **No endpoint auth** in the app (pre-existing).

## Notes for later slices

- **Slice 6:** the first live week shows whether coverage reaches Q18's 80% and how many channels wait in full formats.
- **Slice 7:** save every prediction with a timestamp and model version before the outcome is known, never edited (`FormatPrediction`); B1 from this slice is the model A must beat; Model A uses pace **at discovery** (known before posting, as the handoff requires) and story type; Q11 is needed for Model B.
- **Slice 8:** score each saved prediction against the owner's channel; measure the likely-Short error rate with `creatorContentType`.
