# Slice 5 plan: review integration notes

## Round 1 (independent plan review, 2026-12-23): verdict "not ready"

The reviewer hit its context limit before three checks; I made them myself:
- The evaluator passes the stratum's enrolled count on every evaluation, re-checks included (`EnrolmentEvaluator.cs`, the `EnrolmentFacts` call), so D1 is real.
- MathNet.Numerics 5.0.0 is the newest listed release (`dotnet package search`, 2026-12-23).
- `FormatPredictorArchitectureTests` bars only the OAuth client and the Google SDK.

| # | Finding | Action |
| --- | --- | --- |
| D1 | Deferred channels in a full format are rejected `StratumFull` before anyone checks whether they quit, so fast-filling formats lose their quitters. | Owner chose to keep following them (Q21). Capacity moves to the end of the rules (plan section 2), and rates are built from two parts, q and s (section 1), so channels that reached 3 uploads in a full format inform q without needing their views. |
| D2 | Channels that vanish while deferred are dropped. | A channel that vanishes while deferred is a quitter; a candidate that vanishes before evaluation is shown in the funnel (section 1). |
| D3 | Quitters resolve later than non-quitters, so a snapshot undercounts quitting. | Complete cohorts only: q from channels found at least 120 days ago, s from channels enrolled at least 78 days ago; unresolved older enrolled channels shown as overdue (section 1). |
| D4 | A vanish long after the window flips a stored result. | "Vanished" means vanished during the window (section 3, rule 2); a test proves a later vanish changes nothing. |
| D5 | "Publish + 14 days" would need deleted metadata. | Uses `CohortVideoOutcome.DueAt`; test with metadata gone (rule 5). |
| D6 | No coverage row; coverage start; window never closed. | No row means no checks; window measured from `EnrolledAt`, ending at the earlier of `WindowClosedAt` and enrolment + 62 days; overdue state. The status report's "checks failing" warning is a different measure and keeps its own name. |
| D7 | Pace after enrolment is driven by the outcome. | Pace **at discovery** stored as a derived column at first evaluation (section 2); split on that. Slice 7 note says the same. |
| D8 | Epoch exclusions hit enrolled channels but not quitters. | q uses no views and is pooled across epochs; only s is split by epoch (rule 7). |
| D9 | The Shorts/long split leaves quitters out. | Two default views: by the format's expected length (quitters in) and by each channel's own videos (s only, marked); exact half is mixed (4.7). |
| S1 | Plugging in the fitted hyperparameters makes ranges far too narrow. | Full integration over a 60 × 60 grid of (μ, log M) with weak starting beliefs; draws give every range (4.3). |
| S2 | The all-fail edge case was backwards. | Spread test skipped (p = 1) for a part with all successes or all failures; the grid handles the estimate (4.3, 4.4). |
| S3 | The boundary formula's expectations were wrong and it is unreliable at small n. | Parametric-bootstrap p-value, seeded; thresholds restated (4.4, 7.1). |
| S4 | A significant spread test doesn't separate the leader from the runner-up; many views invite a chance "best". | Best named only on the headline view, with spread p < 0.10 and at least 90% chance the leader beats the runner-up (Q19, 4.5). |
| S5 | The power figure described a different decision; wrong at rare levels. | Relabelled "to compare two formats", unpooled formula, checked against simulation within 25%; ±5 figure uses each format's own Jeffreys range; "all failing" holds the grid weights fixed (4.6). |
| S6 | Average coverage hides the extremes; fragile one-world assertions; stratum target; cross-query overlap; no planted quitters. | Per-extreme coverage floor; fixed even grids of true rates; robust one-world assertions; `StratumTarget` 60 and `ExtraQueryProbability` 0 in that world; planted quitters and vanishes; runtime measured first (7.1, 7.2). |
| S7 | Nits: Jeffreys boundary convention; golden-section on a multi-peak likelihood; MathNet convergence. | Boundary convention stated; the grid replaces the search; reference tests at a = 0.5 and large b (4.1, 4.2). |
| R1 | AI feasibility, work per video and rating status missing. | In every B1 row and on the page, beside the odds (5, 6). |
| R2 | Shorts and long must always be separate. | Both views on the default page (4.7). |
| R3 | No "no format is a good bet" rule. | Q22, proposed: every headline upper bound below 10% (4.5). |
| R4 | Failures must be explicit; per-format funnel. | `RateDto` carries `Failures` and `Quitters`; funnel overall and per format (5). |
| R5 | `source: "ours"` marker. | On every rate object (5). The status DTO's lack of it is pre-existing and left alone. |
| R6 | The owner can't see the page with data. | Screenshots from a planted world loaded into a throwaway local database; no demo mode in the app (7.4). |
| Nits | The date-order test reword; agreement denominator; inactive formats; age at discovery; epoch default; loader scale; file sizes. | All folded in: sections 1, 3, 4.3, 4.7, 4.8 and 5. |

## Round 2 (independent plan review of revision 2, 2026-12-23): verdict "not ready"

**Root cause.** Most of round 2's findings, and round 1's D1, D2, D3 and D8, come from one design choice: a channel got its slot only after posting 3 videos. Posting is tied to success, so the slots leaned toward fast posters, and the two-part model (q times s) kept leaking around the edges. I checked three things in the code before proposing a structural change:
- a slot is counted only on an `Enrolled` outcome (`RunState.Count`);
- tracking cost per channel doesn't depend on when it enrolled;
- "at least 3 uploads" is the handoff's own rule, so changing it is the owner's call.

The owner chose **slot at first sight** (Q23, replacing Q21). Revision 3 is built on it, and drops the two-part model: one group of enrolled channels, quitters as ordinary failures.

| # | Finding | Action in revision 3 |
| --- | --- | --- |
| I1 | Slots go to whichever channel reaches 3 uploads first, so enrolled channels lean toward fast posters. | Gone: the slot is taken at first sight, in found order, before any posting is observed (plan section 2). |
| I2 | q leaks: incomplete 120-day cut-off, Age-failed re-checks labelled TooOld, SubscribersVisible on re-checks, EvaluationError. | Gone with q and re-checks. Evaluation errors are a funnel row outside the rate (section 1). |
| I3 | Spread test cost (about 360 million log-gamma calls per request). | Precomputed log tables, headline view only, run count set from measured runtime (4.3, 4.4, 7.1). |
| I4 | μ grid spacing too coarse. | Logit grid centred on B0, ±6 standard deviations, 60 points; verified by the prototype (4.3). |
| I5 | The extremes coverage floor would likely fail. | Thresholds now come from measured prototype results, with the extremes reported separately and the reason stated (7.1). |
| I6 | Quitters are under-found by video search. | Stated limit on the page and in risks (section 1, risk 3); can't be corrected from the data. |
| I7 | The headline rate has no defined denominator. | One group: N is enrolled channels in complete cohorts, less the listed exclusions; Successes + Failures = N (section 5). |
| N1 | RulesVersion bump. | Done (section 2). |
| N2 | Old StratumFull rows. | No live data exists; developer databases are reset, as the migration script header says (section 2). |
| N3 | EvaluationOrder. | Found order is the enrolment order; no new column (section 1). |
| N4 | Pace divide by zero. | 2-week minimum (section 2). |
| N5 | EnrolmentEvaluator is 353 lines. | Split first (section 2). |
| N6 | Planted-world details. | Spelled out (7.2). |
| N7 | ±5 points for the product q times s. | No product any more; ±5 is on each format's own Jeffreys range (4.6). |
| N8 | Drift assumption. | Stated limit (section 1). |

**Prototype evidence** (`prototypes/b1_prototype.py`, 200 seeds, 40 formats): the measured figures are in plan section 7.1. The prototype first used a flat belief on log M, and its ranges caught the truth only 72% of the time at 5 channels per format (37% for the extremes). With the standard prior from *Bayesian Data Analysis* they caught it 94%. The plan uses that prior.

## Round 3 (independent plan review of revision 3, 2026-12-23): verdict "not ready as written"

This was the last review round allowed. The reviewer said none of its findings argues against slot at first sight; each is a wording, test-design or local fix. All seven important findings were taken. Each fix is below, and so is how I checked the claim first. There is no round 4: the owner decides whether these fixes are enough.

The reviewer confirmed against the code:
- views never decide entry;
- slots fill in found order;
- a vanish closes the window once;
- vanished videos still get their day-14 rows;
- the 78-day cut-off has 2 days' slack;
- emptied uploads don't count as poorly watched.

| # | Finding | Checked | Action |
| --- | --- | --- | --- |
| 1 | The planted world can't produce its planted rates: a "success" that posts nothing more, or vanishes, is scored a failure. | Yes: `TrackingStep.Uploads.cs` registers only videos published from `EnrolledAt`. | Planted successes always post a window video and never vanish; quits and vanishes are drawn among failures only (7.2). |
| 2 | The starting belief isn't the textbook one: BDA's (a+b)^(−5/2) is M^(−1/2) on our scale, not M^(−3/2). | Yes, by the change of variables. | Kept M^(−3/2) as a measured choice and said so. Measured both: with 5 channels per format, ours covered 94% overall and 83% at the extremes; the textbook prior covered 89% and 69% (4.3, 7.1). |
| 3 | Every prototype world had equal channels per format. Leader compared with the runner-up only. μ grid may be too narrow. | Yes: max edge weight reached 1.9% (uneven world) and 7.3% (rare world). | Leader must beat every other format at 90% (4.5). Uneven worlds added for coverage and no-effect naming. The grid doubles its μ range until the outer rows hold under 0.1% of the weight, and a test pins that (4.3, 7.1). |
| 4 | The bootstrap rebuilt the grid on every replicate, so the cost model was wrong. | Yes: the old `lr_stat` called `grid`. | Every replicate reuses the observed grid and tables, in the plan and the prototype; spread calibration re-measured on that code (4.4, 7.1). |
| 5 | "Too many missing" drops low-posting channels, mostly failures. | Logic check: one missed reading empties a 1-video channel. | Missing broken down by window-video count; worst-case B0 with missing counted as failures; 7.2 asserts the gap (section 3 rule 7). |
| 6 | The view-blindness test can't run unchanged. | Yes: `EnrolmentViewBlindnessTests.cs` lines 50 to 80 use `DeferredRecheckDays` and assert `Deferred`. | Its replacement is spelled out and broken once on purpose (section 2 point 5). |
| 7 | Rule 2's "never left out" could be read as exempting vanished channels from the epoch rule. | Wording. | The exemption covers rule 3 only (rule 4 text). |

Nits taken:
- the bias column is relabelled "overall bias";
- `EnrolmentVerdict.cs` is added to the file list;
- `UploadsSeenAtEnrolment` counts only uploads before `EnrolledAt`;
- a best format is named on the default epoch only;
- the Q8 row says plainly that the proposed reading departs from the owner's words.

One nit was not taken as stated. The reviewer said the 88% and 95% full-rule figures were measured with 200 bootstrap runs. The run that produced them set 100 runs explicitly, in a scratch script. The committed prototype now has one `calibrate` mode with 100 runs, and every spread figure in 7.1 was re-measured with it.

A consistency pass after round 3 carried the fixes into the sections that depend on them:
- "what would change our minds" for a named leader now counts failures until the 4.5 naming rule stops holding;
- the worst case is a third figure on every rate, B0 and B1 alike, in the DTO, on the page and in the tests;
- a leader is not named if it wins only because its missing channels are left out.

No reviewer has checked these fixes, because the 3-round limit allows no round 4.
