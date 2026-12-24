# Slice 6 plan: review findings and what changed

## Round 1 (revision 1 to revision 2)

I checked each important finding against the code before acting on it.

| # | Finding | Checked | Change |
| --- | --- | --- | --- |
| 1 | The host `.env` edits do nothing: the prod compose passes no `FormatPredictor` setting, and a restart doesn't pick up changed variables | Verified: `docker-compose.prod.yml` maps only the API key | 4.1 adds the settings to the compose file with today's defaults. The runbook uses `docker compose up -d api` at every switch and for the kill switch. |
| 2 | Q26 couldn't fail: no completeness rule, no activity floor, no pass record, publishing errors only from logs | Verified: one pass per day, kept in memory only; publishing doesn't log Google's reason | Q26 rewritten with seven points. A new pass record (4.2). Google's own Cloud Console count is the project-wide check (O4, O5). |
| 3 | "Quota at full scale" can't come from a week with few channels; the 6,000-unit headroom was never measured | Agreed | Full scale is projected from the cost per channel (5.3) and labelled as a projection. O4 sets a baseline; O2 lists other apps on the project. |
| 4 | Report figures with no source: no rate-limited outcome, refusals write no row, the counts need a guard change, cost has no source | Verified: `QuotaCallOutcome` has 4 values; `LabellingCall` has no cost fields; `ISidecarClient` returns text only | `RateLimited` outcome added. Refusals are counted in the pass record. `CompleteAsync` takes the counts, filled on a not-found answer too. Cost is read from OpenRouter's activity page, so the shared AI layer doesn't change. |
| 5 | The dry day couldn't be checked from the report | Agreed | The evidence is now the pass record's `NotApproved`, `Source=YouTubeApi`, and an empty ledger. |
| 6 | The own-channel check didn't fit the interfaces; its channel ID came from an environment variable; xUnit 2 has no runtime skip | Agreed | The channel ID is pinned. Search goes through the SDK and is mapped by the client's own mapping. Durations are fetched directly. Made-up IDs can't be valid. A custom Fact attribute gives a visible skip. |
| 7 | A timeout can stop the whole API; a bad key causes about 100 calls per batch; SDK retries bypass the meter | Verified: 22 catch blocks skip cancellation errors; no host-option override | The client turns an uncalled-for cancellation into `Upstream`. The collector's outer catches skip only real shutdowns. New `Misconfigured` code stops the pass without splitting. SDK retries are off. |
| 8 | A restart during the ramp reruns the day at new settings | Verified: `_lastRunQuotaDay` is in memory | The pass record makes a finished day stick across restarts. Switches are made after the day's pass. |
| 9 | The validator can't see the API key | Verified | It reads that one value through `IConfiguration`. |
| Security | Key restrictions; key from the vault; summary outside the repo | Agreed | O2 restricts the key to one API, with no IP restriction. 6.0 takes the key into one process only. The summary path refuses the repository. |
| Nits | Uploads bucket wording, the pacer isn't a job, return vs omission rate, decimal parsing, impossible IDs, consequences for questions 2 and 5, public aggregates | Agreed | All changed. The week's report stays out of git (Q31). |
| Pre-existing | Endpoints have no sign-in | Already risk 7 | No change |

## Round 2 (changes only)

| # | Finding | Checked | Change |
| --- | --- | --- | --- |
| 1 | "The compiler finds every place that switches on codes" is false: codes are strings, and the stop decision is written in three places | Verified: `DiscoveryStep.cs:98`, `EnrolmentHistoryReader.IsStop`, `SplittingBatchCaller.IsStop`; the meter ends in a catch-all | One `PublicChannelErrorCodes.Classify`, throwing on an unknown code. One test runs every code through every consumer and checks every known code is classified. |
| 2 | Timeouts and server errors still split, about 198 calls per hung batch | Agreed | New `Transient` code: retried once, then the step stops, never split. Explicit 30-second timeout. A hanging-handler test. |
| 3 | Steps report nothing, so the pass record can't hold per-step endings, and a `Misconfigured` pass counted as finished could never rerun | Verified: `ICollectorStep.RunAsync` returns `Task` | Steps return a `StepOutcome` built from their existing run results. An unfinished pass reruns, at most 3 attempts a day. `NotApproved` counts as finished. Files listed. |
| 4 | Q26 point 4 fails every normal day: enrolment has no cap and stops on a refusal by design; labelling has its daily cap | Verified: no enrolment cap in settings | Q26 splits steps with deadlines (tracking, sweep, discovery: must finish) from steps that can wait (enrolment, labelling: only `Misconfigured`, an error or a Google quota stop fail the day). |
| 5 | The compose table named settings, not the host variables the runbook edits | Agreed | Ten `FP_*` host variables with defaults; the runbook uses them and reads the settings block after each switch. |
| 6 | The projection can't split tracking from enrolment, and the sweep isn't seen inside a week | Agreed: `ExistenceRecheckDays` is 25 | Each ledger row records its step. Sweep and enrolment are estimated by arithmetic and labelled so. |
| 7 | A retention refusal leaves no pass record | Verified: it returns before the pass | It writes a row with that refusal. |
| Other | Bad key may arrive as `badRequest` with details; `forbidden` is too broad; made-up IDs only tested malformed input | Agreed (reason names Moderate) | Details checked; one bogus-key call in the own check; plain `forbidden` stays `Upstream`; well-formed unused IDs added. |
| Nits | Blank key, distinct `Returned`, where the fake handler sits, key in build processes | Agreed | All changed (6.0 builds first, then `--no-build` in try/finally). |

## Round 3 (the last allowed; revision 4 is unreviewed)

All four important findings sat in the daily-run bookkeeping added by revisions 2 and 3, where the same decision was written in five places. Revision 4 replaces those with one code table in section 3 that the other sections point to.

| # | Finding | Checked | Change |
| --- | --- | --- | --- |
| 1 | The timeout paragraph still mapped a timeout to `Upstream`, which splits | Verified: plan line 124; `SplittingBatchCaller` labels any exception `Upstream` | Timeouts and network errors become `Transient` inside the client, so nothing reaches the splitter as an exception. |
| 2 | `Classify` had no category for retry-then-stop, nor for `RetentionUnhealthy` | Verified: `RetentionUnhealthy` is in `Known` | The code table adds `RetryThenStopStep` and `Refuse`, with a row for every code, `RateLimited` included. |
| 3 | A retention refusal marked the day finished and lost it | Verified: retention's first sweep runs at startup with no delay | A refusal is neither an attempt nor a finished day; one row per day, updated in place. |
| 4 | Reruns undid discovery's searches; `Transient` didn't rerun; due and refusal counts aren't kept; two stop codes with no precedence | Verified: the four run results have no due or refusal fields | Only steps whose ending says rerun are rerun; Q26 reads each step's last ending and discovery's searches from the ledger; new run-result fields listed; row order sets severity. |
| Nits | Attempt cap vs a fixed key, labelling's own endings, null codes | Agreed | Recovery is "same day if attempts remain"; labelling's endings named and reported separately; callers keep the null fallback. |
