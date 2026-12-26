# Format Predictor: implementation plan, slice 6 (live collection)

Revision 4, 2026-12-23. Draft for the owner's review. Revisions 2, 3 and 4 fold in review rounds 1, 2 and 3. Revision 4 is unreviewed: round 3 was the last allowed. `claude-integration-notes-slice-6.md` lists each finding and what changed.

This plan extends `claude-plan.md` (slices 0 to 2) and the plans for slices 3, 4 and 5. Their rules still hold:
- official API only, no scraping;
- both flags off by default;
- every rate shows its denominator and range;
- nothing collected from other channels is committed to this public repository.

**Stacking.** Pull requests #65 to #68 (slices 0 to 5) were open when this was written; the owner said he will merge all four. The branch `format-predictor/slice-6` starts from slice 5's head and is rebased onto `v2-rebuild` once they merge.

## What slice 6 delivers

The handoff's row: "Live collection, **only after approval**. Done when one week runs within quota."

Everything before this slice ran on made-up `FIXTURE_` channels. Slice 6 builds the real YouTube client and runs it. It has two parts, because only the first can happen before YouTube approves the audit application:

| Part | What | Needs |
| --- | --- | --- |
| **A. Build** | The live client for the five YouTube calls and its wiring behind the approval gate and quota meter. A record of each daily collector pass. The settings the server needs in order to switch the feature on and off. A one-off check against the owner's own channel. A live-week report. | Plan approval |
| **B. Run** | Deploy, turn the switches on, a two-day ramp, then the measured week | YouTube's approval, plus the owner's go-ahead for each deploy and switch |

Each part ends with a stop for the owner's review: Part A with a pull request and the own-channel check's answers, Part B with the week's report.

**What Part A can't show.** Whether discovery finds enough young channels, how fast formats fill, and whether a week stays within quota. Only Part B shows these.

**What the week can't show.** Quota at the full 2,000 channels. The week starts with few channels, and filling 2,000 may take months. The week's report projects full-scale use from the measured cost per channel (section 5.3), and says that the projection isn't a measurement.

## 1. Rules re-read for this slice (2026-12-23)

The handoff asks for the policy pages to be re-read before planning. Re-read today:
- the quota cost page;
- the derived-metrics policy;
- the developer policies;
- the `videos.batchGetStats` reference.

| Point | Reading today | Effect |
| --- | --- | --- |
| `search.list` | 1 call in its own bucket, 100 a day by default | Unchanged from `policy-notes.md` |
| `channels.list`, `playlistItems.list`, `videos.list` | 1 unit each from the shared 10,000-unit daily pool; each extra page costs again | Unchanged |
| `videos.batchGetStats` | Own bucket: 10,000 calls a day and 600 a minute; up to 50 IDs; an API key is enough for public videos; "invalid, missing, or inaccessible video IDs are omitted from items rather than failing the batch" | Unchanged. The omission rule slice 3 assumed is now **Verified**. The quota cost page no longer lists this method; its own reference page does. |
| Daily reset | Midnight Pacific | Unchanged; the ledger already keys quota days on Pacific time |
| Derived metrics, once approved | Statistics and derived metrics may be kept up to 36 months; titles and other text stay under the 30-day rule; ranking and comparing channels is allowed | Unchanged |
| Same-owner aggregation (III.E.2) | The derived-metrics policy still doesn't say whether approval lifts it | Still question 1 in the application. Part B doesn't start until YouTube answers it (section 6.1). |
| One project per client (III.D.1) | "exactly one (1) API Project" | The API key must belong to the project PBA already uses (owner check O2) |
| `videos.insert` | Its own bucket of 100 a day since June 2026 | Uploads don't spend the shared pool. Publishing's metadata updates, thumbnails and playlist calls, and the analytics poller, still do. |

No page shows a "last updated" date, so the next slice re-reads them again.

## 2. Owner decisions

**Q25, decided 2026-12-23: own-channel check before approval.** The owner chose to allow one check that reads only his own channel (@matthewkruczek), stores nothing and touches no other channel. It departs from the handoff's "run everything on synthetic fixtures" until approval, and only for this check. Section 4.3 says how it is kept to his channel.

The proposals below have defaults; the owner can accept them all or change any:

- **Q26. A day that passes.** One Pacific quota day passes only if all of these hold. "Ending" means a step's last ending that day; the code table in section 3 says which endings fail the day.
  1. Google's own count of the project's shared-pool use stays under 10,000 that day, read from the Cloud Console (O5). This covers publishing and the analytics poller as well, and only Google's count can.
  2. The predictor gets no `quotaExceeded` answer from Google.
  3. Retention let at least one attempt run.
  4. **The steps with deadlines finished:** tracking and the existence sweep each ended `Finished`, with readings or checks done equal to those due, apart from videos that vanished.
  5. **Discovery** made at least one search that day, counted from the day's ledger rows, unless every format is full. Its ending doesn't fail the day under the code table.
  6. **The steps that can wait,** enrolment and labelling, ended any way the code table doesn't mark as failing. Enrolment has no cap of its own, so running out of our budget (`QuotaRefused`) is how it is meant to end. Labelling makes no YouTube calls, so its own endings (`DailyCap`, `MaxRunMinutes`, `PromptDrift`, `ConsecutiveFailures`, `Disabled`, `NoActiveFormats`) don't fail a quota day. The week's report lists them separately, so an AI outage or a prompt drift is still seen.

  The status report works out points 2 to 6 itself; point 1 is the owner's daily glance, or mine if he grants read access (O5).
- **Q27. The measured week** is seven consecutive passing days at full settings, after the ramp. A failed day restarts the count. Ramp days don't count.
- **Q28. The ramp.** Two days before the measured week:
  - **Day 1:** search 10 calls, shared 500 units, labelling off.
  - **Day 2:** search 50 calls, shared 2,000 units, labelling on with a cap of 200 calls, to measure the language model's cost per video, reasoning tokens included (slice 4 left that **Unverified**). The cost is read from OpenRouter's activity page for that model and day, so the central AI layer, which other features share, doesn't change.

  Then the full settings: search 90, shared 4,000, labelling 2,000 a day. Settings change only once the day is settled, so one day never mixes two sets of settings (section 4.2).
- **Q29. Labelling in Part B.** Labelling turns on only if YouTube's answer to application question 4 (titles sent to a language-model provider) is yes. If it is no, labelling stays off, story type isn't available, and slice 7 is re-planned.
- **Q30. The real hand check** (slice 4's 85% gate) is the owner's own action. It happens once at least 100 enrolled channels each have a labelled real video, because the 100-item draw takes one video per channel. It gates slice 7, not slice 6.
- **Q31. The week's report stays out of git.** It holds figures derived from other channels' data, and the repository is public. It goes to the owner as a file; the pull request quotes only our own quota spend and pass or fail per day.

## 3. Part A, step 1: the live client

**New:** `YouTubePublicChannelDataSource : IPublicChannelDataSource` in `PBA.Infrastructure/Services/FormatPredictor`.
- It is its own `YouTubeService`, built with an API key and no OAuth.
- It is separate from `YouTubeApiClient`, which uses the owner's token and `Mine = true`. The handoff says that one must not be used for public lookups.
- SDK: the pinned `Google.Apis.YouTube.v3` 1.75.0.4207, which has `VideosResource.BatchGetStats` (Verified in slice 3).
- **No hidden retries.** The SDK retries some failures on its own by default, and every retry would be a real call that the meter never saw. The client sets `DefaultExponentialBackOffPolicy = None`, so each metered call is exactly one request. Retrying is the collector's job, as built.

| Method | Call | Mapping |
| --- | --- | --- |
| `SearchVideosAsync` | `search.list`, part `snippet`, `type=video`, `order=date`, `q`, `publishedAfter`, `maxResults=50`, `pageToken` | Each item becomes `SearchHit(videoId, snippet.channelId)`. Items without a video ID are skipped and counted. |
| `GetChannelsAsync` | `channels.list`, parts `snippet,statistics,contentDetails`, up to 50 IDs | `ChannelFacts`: `snippet.publishedAt`; subscribers null when `hiddenSubscriberCount`; `videoCount`; `relatedPlaylists.uploads`. Missing channels are left out. |
| `GetUploadsPageAsync` | `playlistItems.list`, part `contentDetails`, `maxResults=50` | `UploadItem(videoId, contentDetails.videoPublishedAt)`. The video's own time, as slice 0 required, never the item's `publishedAt`. An item with no `videoPublishedAt` (a private or removed entry) is skipped and counted. |
| `GetVideoStatsAsync` | `videos.batchGetStats`, parts `id,snippet,statistics,contentDetails`, up to 50 IDs | `VideoStats`: `snippet.publishTime`, duration, views, likes, comments. Counts arrive as strings; a missing like or comment count becomes null. |
| `GetVideoDetailsAsync` | `videos.list`, parts `snippet,status`, up to 50 IDs | `VideoDetails(id, snippet.title, status.madeForKids, snippet.categoryId)` |

Each mapping is a small static function from the SDK's response type to the record, so the own-channel check can run the same mapping on its own requests (section 4.3).

**Duration.** `batchGetStats` returns a duration like `"3.5s"`, and the record holds whole seconds.
- It is parsed as a `decimal` with the invariant culture, so a rounding error can't push a whole number up a second.
- The default rounds **up**, so a video just over a length boundary is never counted under it.
- The own-channel check compares this with `videos.list`'s duration for the same videos, and the default changes if they disagree.
- Tests cover `"0s"`, whole seconds and nine-digit fractions.

**Errors.** Each failure is mapped to a code:

| Google answer | Code | What the collector does |
| --- | --- | --- |
| 403 `quotaExceeded` | `QuotaExceeded` | Closes the bucket for the day, as built |
| 403 or 429 `rateLimitExceeded`, `userRateLimitExceeded` | `RateLimited` | Call fails, bucket stays open, as built |
| 404 `playlistNotFound`, `channelNotFound`, `videoNotFound` | `NotFound` | As built |
| A bad or blocked key: reason `keyInvalid`, `keyExpired`, `accessNotConfigured` or `ipRefererBlocked`, **or** a `badRequest`/`forbidden` whose error details carry `API_KEY_INVALID`, `API_KEY_SERVICE_BLOCKED` or `SERVICE_DISABLED` | **`Misconfigured` (new)** | Stops the whole pass, without splitting |
| A timeout, a network error, or any 5xx | **`Transient` (new)** | Retried once; a second failure stops the step for the pass, without splitting |
| Any other 4xx, a plain `forbidden` included | `Upstream` | As built: retried once, then the batch is halved to find the bad ID |

- **A bad key.** The reason names in the details are **Moderate** confidence: Google has moved where it reports a bad key. The own-channel check makes one call with a deliberately wrong key to see the real answer (section 4.3), and the mapping follows what it sees.
- **A plain `forbidden`** can be about one resource, so it isn't treated as a bad key; it would otherwise stop the pass every day.
- **Built wider than the table (2026-12-24):**
  - A 429 is `RateLimited` whatever its reason, and a 401 is `Misconfigured`. Splitting either would only send more calls.
  - Any `API_KEY_*` detail reason counts as a bad key (IP, referrer and app blocks too), as do `CONSUMER_SUSPENDED`, `CONSUMER_INVALID` and `BILLING_DISABLED`.
  - An answer the SDK can't read (a status below 400, or a body that won't parse) is `Transient`.
  - A video or channel that Google returned without a field its record needs fails the call as `Upstream`. It is never left out, which would read as omitted and count toward vanishing, and never given a default such as 0 views or "not for kids". The splitter then isolates it as one failed ID.
  - The detail text holds only the method, the status and a short reason name, never Google's message or body, because a key error can echo the key.
- **Why `Transient` is new.** Splitting exists to isolate one bad ID in a batch that Google rejected as invalid. Splitting on a timeout or a server error does nothing useful. When Google hangs, one 50-ID batch could cost about 198 calls, each waiting for its timeout.
- **Timeout.** The client sets an explicit 30-second timeout, not the SDK's default.

**One place decides what a code means.** Today the "stop now" decision is written three times:
- `DiscoveryStep` line 98;
- `EnrolmentHistoryReader.IsStop`;
- `SplittingBatchCaller.IsStop`.

The meter's outcome mapping ends in a catch-all. The codes are strings, so the compiler can't check that every place handles a new one. All of them move to one function, `PublicChannelErrorCodes.Classify`. It takes a non-null code and throws on an unknown one. Callers keep today's `CodeOf(...) ?? Upstream` fallback for a failure with no code.

**The code table.** This table is the single statement of what each code does. Sections 4.2 and Q26 refer to it and don't restate it, and the classification test is written from it.

| Code | Category | Step ending | Rerun that step today? | Fails the day? |
| --- | --- | --- | --- | --- |
| `Misconfigured` | `StopPass` | `Misconfigured`, and later steps don't run | Yes, within the attempt cap | Yes |
| `QuotaExceeded` | `StopStep` (that bucket) | `QuotaExceeded` | No: Google closed the bucket | Yes (Q26 point 2) |
| `NotApproved` | `StopStep` | `NotApproved` | No | Yes on a measured day; expected on the dry day |
| `Transient` | `StopStep`, after one retry by the `RetryTransient` wrapper | `Transient` | Yes, within the attempt cap | Only if it is a deadline step's last ending |
| `RateLimited` | `StopStep`, no immediate retry, as built | `RateLimited` | Yes, within the attempt cap | Only if it is a deadline step's last ending |
| `QuotaRefused` | `StopStep` | `QuotaRefused` | No: our budget is spent | For tracking, the sweep, or discovery with no search; not for enrolment |
| `RetentionUnhealthy` | `Refuse` (before any step) | none | Yes, every hour, and not counted as an attempt | Only if no attempt ran all day (Q26 point 3) |
| `NotFound` | `NotFound` (one item) | none: the item is handled as missing, as built | n/a | No |
| `Upstream` | `RetryThenSplit` (one batch) | none: the step goes on | n/a | No |

- **Built differently from revision 4 (2026-12-24):** `NotApproved` stops each step, not the pass, so every step records its own ending, as built. `RateLimited` keeps today's behaviour of stopping at once; the hourly rerun is its retry. `Transient` is retried once in one place, a `RetryTransient` wrapper between the gate and the meter (`ApprovalGated(RetryTransient(Metered(YouTubePublic)))`), so every try is metered and no consumer retries on its own.
- **The order of the rows is their severity.** A step that records two stop codes, as tracking and the sweep do (`StatsStopCode` and `SharedStopCode`), takes the more severe one, the higher row, as its ending.
- A step that throws ends `Error`, which reruns within the cap and fails the day if it is a deadline step's last ending.
- The test runs every row through every consumer: discovery, enrolment, the splitter, tracking, the sweep and the meter. It also checks that every code in the known list has a row, so a missed consumer or a code added later fails it.

**Timeouts can't stop the server.** An HTTP timeout surfaces in .NET as a cancellation error even though nobody cancelled. The predictor's catch blocks skip cancellation errors (22 of them, found by search). One that gets through reaches the hosted service, and .NET's default then **stops the whole API**, publishing included. The fix is at two places that cover the class:
1. The live client turns a cancellation that the caller didn't ask for into `Transient`, and catches network errors itself and returns `Transient` too, so no exception reaches the splitter, which would label it `Upstream` and split.
2. The collector's two outer catches change from "not a cancellation error" to "unless the app is shutting down". So no stray cancellation, from this client or the labeller's AI calls, can stop the server.

The test throws a timeout from a step while the app isn't shutting down. The pass must end as failed while the service keeps running.

**The key never leaves memory.** *Built differently (2026-12-24, after the security review):* the key travels in Google's `x-goog-api-key` header, not the `key=` query parameter, so no URL that a log, trace or proxy records holds it. That Google accepts the header for the YouTube Data API is **Verified**: the own-channel check ran on 2026-12-24, every call carried the key only in the header, and Google answered them all (section 4.3). The client, its service key and the wrappers' `Inner` are internal, and the HTTP-factory test seam is keyed to the client, so no other code can reach Google past the gate. The client must:
- never log a request URL;
- keep the key out of every error message it builds;
- not use the app's logged `HttpClient` pipeline.

A test sends errors through the client and checks that no log line or error text contains the key.

**Tests** (new `YouTubePublicChannelDataSourceTests`):
- A fake HTTP handler, passed to the SDK through its initializer's `HttpClientFactory`, returns hand-written JSON shaped like each reference page. All IDs are `FIXTURE_`. No real response is recorded or committed.
- Covered:
  - every mapping and its request parameters;
  - hidden subscribers, skipped items and string counts;
  - duration parsing;
  - every error code, including a timeout with the caller's token live, and a bad key reported only in the error details;
  - exactly one request for a 503, with the fake handler installed through an `HttpClientFactory` whose `CreateHandler` returns it, so the SDK's own retry layer sits above it;
  - a hanging response: one retry, then the step stops;
  - an empty batch, and cancellation;
  - the key never appearing in logs.
- Each new test is broken once on purpose and shown to fail.

## 4. Part A, step 2: wiring, the pass record, and the own-channel check

### 4.1 Wiring and settings

`PublicChannelDataSourceFactory` builds `YouTubeApi` as `ApprovalGated(Metered(YouTubePublic))`, as slice 1 planned, with the gate outside so an unapproved call reserves nothing.

**Startup validator.** It stops rejecting `YouTubeApi`. Instead it requires the API key whenever the source is `YouTubeApi`. It reads that one value through `IConfiguration`, because `YouTubeOAuthOptions` has required fields that a fixture-only host doesn't set.

**The server's settings.** The production compose file passes no `FormatPredictor` setting to the container today, so editing the server's `.env` would change nothing (Verified). `docker-compose.prod.yml` gains each setting slice 6 switches. Each reads a named variable from the host's `.env`, as the API key already does (`${YOUTUBE_API_KEY:-}`), with a default that keeps today's behaviour:

| Host variable | Setting | Default |
| --- | --- | --- |
| `FP_ENABLED` | `FormatPredictor:Enabled` | `false` |
| `FP_SOURCE` | `FormatPredictor:Source` | `Fixture` |
| `FP_DERIVED_METRICS_APPROVED` | `FormatPredictor:DerivedMetricsApproved` | `false` |
| `FP_APPROVAL_REFERENCE` | `FormatPredictor:ApprovalReference` | empty |
| `FP_SHARED_DAILY_UNITS` | `FormatPredictor:Quota:SharedDailyUnits` | 4000 |
| `FP_SEARCH_DAILY_CALLS` | `FormatPredictor:Quota:SearchDailyCalls` | 90 |
| `FP_LABELLING_ENABLED` | `FormatPredictor:Labelling:Enabled` | `false` |
| `FP_LABELLING_MAX_CALLS_PER_DAY` | `FormatPredictor:Labelling:MaxCallsPerDay` | 2000 |
| `FP_VANISH_AFTER_MISSES` | `FormatPredictor:Tracking:VanishAfterMisses` | 2 |
| `FP_MIN_HOURS_BETWEEN_MISSES` | `FormatPredictor:Tracking:MinHoursBetweenMisses` | 20 |

- A setting changes only when the container is recreated (`docker compose up -d api`), not on a plain restart.
- After every switch, the runbook reads the status report's settings block to confirm the new values arrived. The block gains any of these settings it doesn't show yet.
- **The key check.** An empty `${YOUTUBE_API_KEY:-}` reaches the app as an empty string, so the validator treats blank as missing.

**Tests:**
- With the live source but no approval, every one of the five calls returns `NotApproved`, reserves no quota and sends no HTTP request. The fake handler fails the test if it is called.
- With approval and a reference, each call goes through the meter and reserves its cost.
- The validator refuses the live source without a key.
- The fixture path is unchanged.

### 4.2 A record of each daily pass

The collector runs one pass per Pacific day: it checks hourly and skips a day it has already run. Today it keeps neither the "already ran" fact nor the pass's outcome anywhere but memory, and its steps report nothing back: `ICollectorStep.RunAsync` returns a bare `Task` (Verified). So:
- a restart runs a second pass the same day, perhaps at new settings;
- nothing can show that a day's pass finished, or how each step ended.

**Steps report how they ended.**
- `ICollectorStep.RunAsync` returns a `StepOutcome`: the ending (`Finished`, `NotApproved`, `QuotaRefused`, `QuotaExceeded`, `Misconfigured`, `Transient`, its own failure stop, or `Error`), items due, items done, and refusals.
- Each step builds it from its run result. Done counts are already there; due counts and refusals are not, so the run results gain them:
  - `TrackingRunResult`: readings due (today a local in `TrackingStep.Settle.cs`) and refusals;
  - `ExistenceSweepRunResult`: checks due (today a local in `ExistenceSweepStep.Channels.cs`) and refusals;
  - `EnrolmentRunResult`: channels awaiting evaluation, and refusals;
  - `LabellingRunResult`: videos awaiting labels (it makes no YouTube calls, so no refusals);
  - discovery reports its own counts.
- The ending comes from the code table, the more severe stop code winning.
- A step that throws is recorded as `Error` by the collector.
- `Misconfigured` stops the rest of the pass.

**New table `CollectorPassRun`.** Each row holds:
- the quota day, attempt number, start and finish times, and the settings in force (the budgets and switches, never the key);
- each step's outcome;
- or, when retention refused the pass, that refusal and its reason, with no steps.

The row is written at the start and completed last, the poller's pattern the handoff asks for.

**Reruns.** Each step's ending is looked up in the code table.
- A step whose ending says "rerun" (or that never ran because an earlier `Misconfigured` stopped the pass, or because the process died) is rerun on the next hourly tick. Steps that reached any other ending are not rerun that day. The order among the steps that do run is unchanged.
- Each such rerun is one attempt; a day has at most 3. A key fixed by recreating the container is recovered the same day if attempts remain, otherwise the next day.
- `NotApproved` doesn't rerun, so the dry day doesn't run every hour.
- **A settled day** is one with no step left to rerun, or with its attempts used up. Setting switches in the runbook wait for a settled day.
- **A retention refusal** is neither an attempt nor a finished day. The day keeps one refusal row, updated in place with a count and the last reason, so the hourly retries leave one row, not 24. Today's behaviour, trying again next hour, is kept.
- Q26 reads each step's last ending, and discovery's searches from the day's ledger rows, so a rerun that finds no budget left doesn't undo the first attempt's searches.

Rows follow the ledger's retention.

**Tests:**
- A restart after a day whose steps all reached non-rerun endings doesn't run again.
- A rerun runs only the steps whose endings say rerun, up to 3 attempts.
- Each code-table row produces its ending, and two stop codes resolve to the more severe.
- `Misconfigured` stops the later steps, which then rerun.
- Retention refusals update one row and don't use an attempt.
- A crash mid-pass leaves the unfinished steps to rerun.
- The step order is unchanged.

### 4.3 The own-channel check (Q25)

It is a test, not app code, so nothing in the running app can reach YouTube outside the gate. `OwnChannelLiveCheck` lives in the Infrastructure tests.

**When it runs.**
- A custom `LiveOwnChannelFact` attribute marks it skipped, as a visible skip and not a silent pass, unless the key is in an environment variable.
- The key comes from the DevSecrets vault into that one process only (section 6.0 has the command). It is never set as a lasting variable.

**Kept to the owner's channel.**
- His channel ID is pinned in the test: `UCZ3-8txSHf0tsTbrm98p8_w`, already public in `docker-compose.prod.yml`. It doesn't come from an environment variable, so a wrong value can't point it at a stranger's channel.
- Every video ID it asks about comes from that channel's own uploads list.
- It uses two kinds of made-up ID:
  - **Malformed** ones, with a character a YouTube ID can't have (`FIXTURE!0001`). These show how Google answers an invalid ID, which the splitter exists for.
  - **Well-formed but unused** ones: 11 characters from YouTube's alphabet, random, so the chance of matching a real video is about one in ten billion. These show the omission behaviour.
  - Where the owner has a deleted or private video of his own, its ID is better still, and the check uses it if he names one.
- The search calls the SDK directly with `channelId` set to his channel, then runs the client's own search mapping on the answer. The production interface gains no channel filter.
- Before it writes anything, it fails if any returned channel ID differs from his.

**Stores nothing.**
- It writes one summary: counts, yes/no answers and field names. No titles.
- The summary goes to a temporary folder, and the test refuses any path inside the repository.
- The summary isn't pasted into the pull request; only its yes/no answers are.

**Answers it gives:**
1. every mapped field arrives as expected;
2. how `batchGetStats` and `videos.list` treat a malformed ID and a well-formed unused one, and a batch of only well-formed unused IDs (empty list or not-found error, still **Unverified** in slice 3);
3. what a made-up playlist ID returns;
4. whether the uploads list's count matches the channel's video count;
5. whether `batchGetStats` and `videos.list` (asked for `contentDetails` directly in the check) agree on durations;
6. how subscriber counts are rounded;
7. what it spent per bucket;
8. what Google returns for a deliberately wrong key (one call, which spends no quota on the owner's project), so the `Misconfigured` mapping matches it.

**Cost:** under 20 shared units, 1 search call and a few `batchGetStats` calls. It doesn't go through the ledger, because the ledger is the collector's.

**Not answerable here:** whether a deleted video and a private one look the same. An API key can't see the owner's private videos either. Part B measures it.

**As built (2026-12-24):**
- The steps live in `OwnChannelCheckRunner`, apart from the test that runs them, and the whole run is rehearsed offline against a fake YouTube (`OwnChannelCheckRehearsalTests`). The rehearsal proves it keeps to his channel, sends the key only in the header, stays under 20 shared units, stores no title, key or ID, and stops before writing when an answer names a stranger.
- Only safety stops end the run: an answer naming another channel or a video not his, a summary path inside a repository, or his own channel not answering. Any other odd answer is recorded and the remaining questions still run. An answer that differs from what the collector's code assumes is listed as a surprise, and the test fails on any surprise after the summary is written.
- The error probes (malformed and unused IDs, the made-up playlist, the wrong key) go to the SDK directly. The client reduces an unknown reason to "other", and those reasons are what the probes are for. Each records Google's status, its reason names (anything that isn't letters and underscores is withheld) and the code the client's mapping gives the same answer.
- Unused IDs are generated at run time, with a last character a real 64-bit ID can have. The wrong-key call uses the test fixture key, never a lookalike of a real one, and reports whether Google's reason names an invalid key: only that shows Google read the header.
- The uploads walk stops at 8 pages and says so when it does.
- These count as surprises too: a durations difference of more than one second (one second is the rounding up, shown in the counts for the rounding decision), a duration that won't parse, a failed durations call, and an unused ID that comes back as anything but an omission (the collector reads a missing ID as a vanished video). The malformed-ID case is recorded only, since the collector never sends one.
- A timeout on one probe is recorded as a surprise and the rest still run. Only a cancellation the caller asked for stops the run.

**Result (run 2026-12-24 on the owner's machine, test passed, no surprises).** The summary stayed in the user temp folder, outside the repository. Its answers, by question:
1. Every mapped field arrived as expected: yes, for `channels.list`, `playlistItems.list`, `search.list`, `batchGetStats` and `videos.list` (50 of 50 asked returned by both video calls). No likes or comments were hidden.
2. A malformed ID and a well-formed unused ID are both left out silently by `batchGetStats` and `videos.list`: the call succeeds and returns only the real video. A batch of only unused IDs returns an empty list, not a not-found error. This settles slice 3's **Unverified** item, and it matches the collector, which reads a missing ID as a vanished video.
3. A made-up playlist ID returns 404 `playlistNotFound`, which the client maps to `NotFound`, as the collector assumes.
4. The uploads list's count matches the channel's video count: yes, without hitting the page cap.
5. Durations: `batchGetStats` and `videos.list` agreed exactly on all 50 videos compared, with no rounding difference at all.
6. Subscriber rounding: not answerable from this channel. Its count has too few digits for YouTube's rounding to show. It stays open for Part B.
7. Spend: 15 calls in all, 9 shared, 4 `batchGetStats`, 1 search and 1 wrong-key call, inside the plan's cost.
8. A wrong key returns 400 with reasons `badRequest` and `API_KEY_INVALID`, which the client maps to `Misconfigured`, as built.

## 5. Part A, step 3: the live-week report

### 5.1 Ledger changes

- **`QuotaCallOutcome` gains `RateLimited`.** Today a rate-limited call is folded into `Failed`.
- **`Requested` and `Returned`** counts are added to `QuotaLedgerEntry`, for batch calls only, so the share of IDs YouTube silently leaves out can be measured.
  - `IQuotaGuard.CompleteAsync` takes them.
  - The meter fills them on success, and on a not-found answer that means every ID was left out (returned 0), so omissions aren't understated.
- `Returned` counts the distinct requested IDs that came back, not the number of items, so a duplicate can't inflate it.
- **Each row records its step.** `channels.list` and `playlistItems.list` serve enrolment as well as tracking, so per-step cost needs it. The collector sets the current step in a pass-scoped holder before each step, and the meter reads it.
- **Refusals** by our own ceiling write no ledger row, by design. They are counted in the pass record instead (section 4.2).

These come in a migration and `scripts/migrate-add-format-predictor-live.sql`.

### 5.2 New block on the status report: `LiveWeek`

For each of the last 7 quota days:

| Figure | From |
| --- | --- |
| Use per bucket against our budget and Google's limit | ledger |
| Calls by outcome: succeeded, failed, quota exceeded, rate limited | ledger |
| Steps stopped, by reason, including refusals | pass record |
| Return rate (returned ÷ requested) for `batchGetStats` and `videos.list`; the omission rate is one minus it | ledger |
| Search calls, hits, new channels found, channels enrolled | ledger and the existing funnel |
| Enrolled per format, against the 50 target | existing funnel |
| Readings due and taken | pass record |
| `Passes` yes or no for points 2 to 6 of Q26, with the failing point named | all of the above, plus the pass record's retention refusals |

Point 1 of Q26 (Google's project-wide count) isn't in the report, and the report says so beside the verdict.

### 5.3 Projection to full scale

The block shows measured shared units per day **for tracking alone** (from the step on each ledger row), per tracked channel. From that it projects tracking's shared-pool use at 2,000 channels, labelled as a projection.

Two parts aren't measured inside a week and are added by arithmetic, labelled as estimates:
- **The existence sweep** re-checks each channel and video every 25 days (`ExistenceRecheckDays`), longer than the week. Its cost is the number of batch calls it needs over 25 days, divided by 25.
- **Enrolment** is a one-off cost per channel, shown separately as units per enrolled channel, because it stops once the cohort is full.

**Tests:** the per-day figures on a planted ledger and pass record, with:
- the Pacific day boundary;
- an empty day (fails point 6);
- a day failing each point;
- the projection's arithmetic.

Each test is broken once on purpose.

**Measured in Part B, not built now:** coverage of day-14 readings (Q18's 80%), the share of enrolled channels posting fewer than 3 videos, and how fast formats fill. These come from the slice 5 results page once channels resolve, so slice 5 needs no change.

## 6. Part B: the run (after approval)

Nothing in this section happens without YouTube's approval and the owner's go-ahead at each step. It is a runbook, not code.

### 6.0 The own-channel check (Part A, owner's machine)

Run once by me, locally, after Part A is built:

```powershell
dotnet build tests/PBA.Infrastructure.Tests -m:4
Import-Module C:\Users\kruz7\.devsecrets\DevSecrets.psm1
try {
  $env:FP_OWN_CHECK_KEY = Get-DevSecret -Name YOUTUBE_API_KEY
  dotnet test tests/PBA.Infrastructure.Tests --no-build --filter "Category=LiveOwnChannel"
} finally {
  Remove-Item Env:FP_OWN_CHECK_KEY -ErrorAction SilentlyContinue
  dotnet build-server shutdown
}
```

Building first, then running with `--no-build`, keeps the key out of the build processes that stay alive after a build. The last line stops any that remain.

### 6.1 Before anything is deployed

The owner:
- **O1.** Records YouTube's approval and its written answers to the five application questions in `policy-notes.md`:
  - **Question 1** (combining channels with different owners): if no, Part B stops. The handoff's fallback is a licensed data provider, which would need its own plan.
  - **Question 2** (keeping a derived outcome for a vanished channel): if no, slice 5's outcome rule for vanished channels is re-planned before results resolve.
  - **Question 3** (keeping IDs): if hashing is required, Part B stops and the plan is revised.
  - **Question 4** decides labelling (Q29).
  - **Question 5** (an approved way to spot Shorts): if yes, slice 8 uses it.
- **O2.** Confirms the API key belongs to the Google Cloud project PBA already uses for YouTube (III.D.1), restricts the key to the YouTube Data API v3, and lists any other app that uses that project. No IP restriction, because the Mac Mini's address changes and the own-channel check runs on Windows.
- **O3.** Approves the deploy.
- **O4.** Reads the project's last 7 days of shared-pool use on the Cloud Console's quota page, as the baseline for what publishing and the poller spend today. The 6,000 units left beside the predictor's 4,000 have never been measured.
- **O5.** Each day of the ramp and the week, reads the same page, or grants a read-only monitoring role so I can read it and report it. Granting that role is a permission change, so it is the owner's call.

### 6.2 Deploy (owner's go-ahead)

1. Check tzdata in the API image.
2. Apply, in order:
   - `migrate-add-format-predictor.sql`
   - `-tracking.sql`
   - `-labelling.sql`
   - `confirm-format-ratings.sql`
   - `-results.sql`
   - `-live.sql`
3. In the Mac Mini's `.env`:
   - set `FP_SOURCE=YouTubeApi`;
   - set `FP_ENABLED=true`;
   - leave `FP_DERIVED_METRICS_APPROVED=false`;
   - check `YOUTUBE_API_KEY` is set.
   Then `docker compose up -d api`, and read the status report's settings block.
4. **Dry day.** Evidence that the gate holds on the real host before anything can be collected:
   - the status report shows `Source=YouTubeApi` and approval off;
   - the day's pass record shows discovery stopped as `NotApproved`;
   - the ledger has no rows.

### 6.3 Ramp, then the week (owner's go-ahead for each switch)

Each switch is made once that day is settled, then `docker compose up -d api`. The new settings take effect at the next Pacific day.

1. Set `FP_DERIVED_METRICS_APPROVED=true` and `FP_APPROVAL_REFERENCE` to YouTube's case reference, with day 1's ramp settings (`FP_SEARCH_DAILY_CALLS=10`, `FP_SHARED_DAILY_UNITS=500`).
2. After day 1, read the report and Google's count. Stop if any point of Q26 failed.
3. Day 2's settings, labelling on if Q29 allows. After day 2, read the model cost per video from OpenRouter.
4. Full settings. The measured week starts at the next Pacific day.

### 6.4 During the week

- **Daily, about 10 minutes:**
  - read the `LiveWeek` block;
  - read Google's count (O5);
  - check that the day's real uploads went out.
  I can do the first and third over SSH and report them in one line.
- **Miss rules.** Slice 3's settings for partial batches (`FP_VANISH_AFTER_MISSES`, `FP_MIN_HOURS_BETWEEN_MISSES`) are tuned from the measured omission rates. A change is a setting, needs the owner's go-ahead, and is made once the day is settled.
- **Kill switch:** `FP_ENABLED=false`, then `docker compose up -d api`. Stored data stays under its retention rules, so turning off deletes nothing early.

### 6.5 The week's report (Q31)

A file for the owner, kept out of git. It covers:
- each day's pass or fail and why;
- spend per bucket;
- Google's count;
- omission rates;
- discovery yield per query;
- enrolment per format;
- labelling cost;
- the full-scale projection;
- which "to confirm in slice 6" questions it answered (section 8);
- the days still needed before results can resolve: 78 days from enrolment, slice 5's finding.

## 7. Files

**Part A, new:**
- `Services/FormatPredictor/YouTubePublicChannelDataSource.cs`, plus `YouTubePublicMappings.cs` and `YouTubeErrorMapping.cs` to stay under 400 lines
- `Domain/Entities/FormatPredictor/CollectorPassRun.cs`, plus its configuration
- `ErrorClassificationTests.cs` (every code through every consumer)
- `Features/FormatPredictor/Queries/LiveWeekStatusReader.cs`
- tests: `YouTubePublicChannelDataSourceTests.cs`, `OwnChannelLiveCheck.cs`, `LiveOwnChannelFactAttribute.cs`, `CollectorPassRunTests.cs`, `LiveWeekStatusTests.cs`
- the migration, plus `scripts/migrate-add-format-predictor-live.sql`

**Part A, changed:**
- `PublicChannelDataSourceFactory.cs`
- `FormatPredictorOptionsValidator.cs`
- `PublicChannelErrorCodes.cs` (`Misconfigured`, `Transient`, `Classify`)
- the three places that decide "stop now" today: `DiscoveryStep.cs`, `EnrolmentHistoryReader.cs`, `SplittingBatchCaller.cs`
- `ICollectorStep.cs` (returns `StepOutcome`) and every step: `DiscoveryStep`, `TrackingStep`, `ExistenceSweepStep`, `EnrolmentEvaluator`, `LabellingStep`
- new `StepOutcome.cs` and a pass-scoped `CurrentStep` holder
- `MeteredPublicChannelDataSource.cs` and `IQuotaGuard`/`QuotaGuard` (the two counts)
- `QuotaLedgerEntry.cs`, `QuotaCallOutcome.cs`
- `FormatPredictorCollectorService.cs` (pass record, outer catches)
- the status DTOs and handler, including the settings block
- `docker-compose.prod.yml` (the settings in 4.1)

**Part B:** no code. The report is a file kept out of git.

Nothing in publishing, OAuth or existing analytics changes. The compose file is shared, but only gains new lines for this feature.

## 8. Questions this slice settles

From earlier plans, where they were marked "confirm in slice 6":

| Question | Settled by |
| --- | --- |
| Partial-batch pattern; empty list vs not-found error for an all-missing batch | Own-channel check settled the form (2026-12-24: missing IDs are left out, an all-missing batch is an empty list); Part B (rates) |
| A deleted video and a private video look the same | Part B |
| Uploads list not-found for a channel with no public videos | Part B |
| Discovery yield and how fast formats fill | Part B |
| Quota at full scale | **Projected** from the week, not measured |
| Reasoning tokens in the labeller's cost | Part B, ramp day 2 |
| Duration rounding | Own-channel check, settled 2026-12-24: the two calls agree exactly |
| Subscriber count rounding | Part B (the owner's channel is too small to show it) |

## 9. Risks

1. **Approval may take weeks, or be refused.** Part A doesn't wait for it. A refusal, or "no" to question 1, ends live collection by this route (section 6.1).
2. **Publishing shares the shared pool.** Its metadata calls and the analytics poller spend from the same 10,000 units; uploads no longer do. The predictor's budget is 4,000. A Google `quotaExceeded` closes the predictor's bucket for the day, as built. Google's own daily count (O4, O5) is the only reliable check, because publishing doesn't log Google's reason when a call fails.
3. **Discovery may yield too little.** 100 searches a day, most hits too old or too big. The week measures it. Filling 2,000 channels could take months; a quota increase is an owner decision already in the application.
4. **The own-channel check bypasses the gate.** It is kept to a test that is skipped unless the key is given to that one process. Its channel is pinned, it refuses any channel but the owner's, and it stores nothing.
5. **The API key in a URL.** Handled in section 3 and tested; the key is restricted to one API (O2).
6. **No result before about 78 days** after the first enrolment (slice 5's finding). The week proves collection, not odds.
7. **Older code:** the endpoints have no sign-in or rate limit. The host is on the owner's private network.
