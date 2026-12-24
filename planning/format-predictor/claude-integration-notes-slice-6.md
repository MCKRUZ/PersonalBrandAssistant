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
