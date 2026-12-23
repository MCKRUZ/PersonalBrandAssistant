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
