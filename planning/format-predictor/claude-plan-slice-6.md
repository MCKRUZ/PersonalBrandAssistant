# Format Predictor: implementation plan, slice 6 (live collection)

Revision 2, 2026-12-23. Draft for the owner's review. Revision 2 folds in review round 1. `claude-integration-notes-slice-6.md` lists each finding and what changed.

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

- **Q26. A day that passes.** One Pacific quota day passes only if all of these hold:
  1. Google's own count of the project's shared-pool use stays under 10,000 that day, read from the Cloud Console (O5). This covers publishing and the analytics poller as well, and only Google's count can.
  2. The predictor gets no `quotaExceeded` answer from Google.
  3. The day's collector pass is recorded as finished (section 4.2).
  4. No step stopped on our own ceiling (`QuotaRefused`), on a Google quota stop, or on a configuration error.
  5. Tracking took every reading due that day, apart from videos that vanished.
  6. Discovery made at least one search, unless every format is full.
  7. Retention is healthy.

  The status report works out points 2 to 7 itself; point 1 is the owner's daily glance, or mine if he grants read access (O5).
- **Q27. The measured week** is seven consecutive passing days at full settings, after the ramp. A failed day restarts the count. Ramp days don't count.
- **Q28. The ramp.** Two days before the measured week:
  - **Day 1:** search 10 calls, shared 500 units, labelling off.
  - **Day 2:** search 50 calls, shared 2,000 units, labelling on with a cap of 200 calls, to measure the language model's cost per video, reasoning tokens included (slice 4 left that **Unverified**). The cost is read from OpenRouter's activity page for that model and day, so the central AI layer, which other features share, doesn't change.

  Then the full settings: search 90, shared 4,000, labelling 2,000 a day. Settings change only after the day's pass has finished, so one day never mixes two sets of settings (section 4.2).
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
| 400 or 403 `keyInvalid`, `keyExpired`, `accessNotConfigured`, `ipRefererBlocked`, `forbidden` | **`Misconfigured` (new)** | Stops the whole pass for the day, without splitting batches |
| anything else; network errors; **a timeout** | `Upstream` | As built |

`Misconfigured` is new because a bad key would otherwise count as `Upstream`. The batch splitter would then halve every 50-ID batch down to single IDs, spending about 100 calls on each batch that can never succeed. Every step that reads codes learns the new one, and the compiler finds them: the code list becomes an exhaustive switch.

**Timeouts can't stop the server.** An HTTP timeout surfaces in .NET as a cancellation error even though nobody cancelled. The predictor's catch blocks skip cancellation errors (22 of them, found by search). One that gets through reaches the hosted service, and .NET's default then **stops the whole API**, publishing included. The fix is at two places that cover the class:
1. The live client turns a cancellation that the caller didn't ask for into `Upstream`.
2. The collector's two outer catches change from "not a cancellation error" to "unless the app is shutting down". So no stray cancellation, from this client or the labeller's AI calls, can stop the server.

The test throws a timeout from a step while the app isn't shutting down. The pass must end as failed while the service keeps running.

**The key never leaves memory.** The API key travels in the request's query string. The client must:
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
  - every error code, including a timeout with the caller's token live;
  - exactly one request for a 503;
  - an empty batch, and cancellation;
  - the key never appearing in logs.
- Each new test is broken once on purpose and shown to fail.

## 4. Part A, step 2: wiring, the pass record, and the own-channel check

### 4.1 Wiring and settings

`PublicChannelDataSourceFactory` builds `YouTubeApi` as `ApprovalGated(Metered(YouTubePublic))`, as slice 1 planned, with the gate outside so an unapproved call reserves nothing.

**Startup validator.** It stops rejecting `YouTubeApi`. Instead it requires the API key whenever the source is `YouTubeApi`. It reads that one value through `IConfiguration`, because `YouTubeOAuthOptions` has required fields that a fixture-only host doesn't set.

**The server's settings.** The production compose file passes no `FormatPredictor` setting to the container today, so editing the server's `.env` would change nothing (Verified). `docker-compose.prod.yml` gains each setting slice 6 switches, read from the host's `.env`, with defaults that keep today's behaviour:

| Setting | Default |
| --- | --- |
| `Enabled` | `false` |
| `Source` | `Fixture` |
| `DerivedMetricsApproved` | `false` |
| `ApprovalReference` | empty |
| `Quota:SharedDailyUnits` | 4000 |
| `Quota:SearchDailyCalls` | 90 |
| `Labelling:Enabled` | `false` |
| `Labelling:MaxCallsPerDay` | 2000 |

The API key is already passed through. A setting changes only when the container is recreated (`docker compose up -d api`), not on a plain restart; the runbook says so at every switch.

**Tests:**
- With the live source but no approval, every one of the five calls returns `NotApproved`, reserves no quota and sends no HTTP request. The fake handler fails the test if it is called.
- With approval and a reference, each call goes through the meter and reserves its cost.
- The validator refuses the live source without a key.
- The fixture path is unchanged.

### 4.2 A record of each daily pass

The collector runs one pass per Pacific day: it checks hourly and skips a day it has already run. Today it keeps neither the "already ran" fact nor the pass's outcome anywhere but memory. So:
- a restart runs a second pass the same day, perhaps at new settings;
- nothing can show that a day's pass finished.

**New table `CollectorPassRun`.** Each row holds:
- the quota day, start and finish times, and the settings in force (the budgets and switches, never the key);
- per step: how it ended (finished, `NotApproved`, `QuotaRefused`, `QuotaExceeded`, `Misconfigured`, its own failure stop, or error), plus items due and items done.

The row is written at the start and completed last, the poller's pattern the handoff asks for. On startup, the collector skips a day with a **finished** pass. It reruns a day whose pass started but didn't finish, so a crash is still recovered the same day. Rows follow the ledger's retention.

**Tests:**
- A restart after a finished pass doesn't run again.
- A restart after an unfinished pass does.
- Each step's ending is recorded.
- A crash mid-pass leaves the row unfinished.

### 4.3 The own-channel check (Q25)

It is a test, not app code, so nothing in the running app can reach YouTube outside the gate. `OwnChannelLiveCheck` lives in the Infrastructure tests.

**When it runs.**
- A custom `LiveOwnChannelFact` attribute marks it skipped, as a visible skip and not a silent pass, unless the key is in an environment variable.
- The key comes from the DevSecrets vault into that one process only (section 6.0 has the command). It is never set as a lasting variable.

**Kept to the owner's channel.**
- His channel ID is pinned in the test: `UCZ3-8txSHf0tsTbrm98p8_w`, already public in `docker-compose.prod.yml`. It doesn't come from an environment variable, so a wrong value can't point it at a stranger's channel.
- Every video ID it asks about comes from that channel's own uploads list.
- Its made-up IDs contain characters a YouTube ID can't have (for example `FIXTURE!0001`), so they can never match a real video.
- The search calls the SDK directly with `channelId` set to his channel, then runs the client's own search mapping on the answer. The production interface gains no channel filter.
- Before it writes anything, it fails if any returned channel ID differs from his.

**Stores nothing.**
- It writes one summary: counts, yes/no answers and field names. No titles.
- The summary goes to a temporary folder, and the test refuses any path inside the repository.
- The summary isn't pasted into the pull request; only its yes/no answers are.

**Answers it gives:**
1. every mapped field arrives as expected;
2. how `batchGetStats` and `videos.list` treat a made-up ID, and a batch of only made-up IDs (empty list or not-found error, still **Unverified** in slice 3);
3. what a made-up playlist ID returns;
4. whether the uploads list's count matches the channel's video count;
5. whether `batchGetStats` and `videos.list` (asked for `contentDetails` directly in the check) agree on durations;
6. how subscriber counts are rounded;
7. what it spent per bucket.

**Cost:** under 20 shared units, 1 search call and a few `batchGetStats` calls. It doesn't go through the ledger, because the ledger is the collector's.

**Not answerable here:** whether a deleted video and a private one look the same. An API key can't see the owner's private videos either. Part B measures it.

## 5. Part A, step 3: the live-week report

### 5.1 Ledger changes

- **`QuotaCallOutcome` gains `RateLimited`.** Today a rate-limited call is folded into `Failed`.
- **`Requested` and `Returned`** counts are added to `QuotaLedgerEntry`, for batch calls only, so the share of IDs YouTube silently leaves out can be measured.
  - `IQuotaGuard.CompleteAsync` takes them.
  - The meter fills them on success, and on a not-found answer that means every ID was left out (returned 0), so omissions aren't understated.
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
| `Passes` yes or no for points 2 to 7 of Q26, with the failing point named | all of the above, plus retention health |

Point 1 of Q26 (Google's project-wide count) isn't in the report, and the report says so beside the verdict.

### 5.3 Projection to full scale

The block also shows measured shared units per tracked channel per day, and discovery's search use. From them it projects the shared-pool use at 2,000 tracked channels, labelled as a projection.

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
Import-Module C:\Users\kruz7\.devsecrets\DevSecrets.psm1
$env:FP_OWN_CHECK_KEY = Get-DevSecret -Name YOUTUBE_API_KEY
dotnet test tests/PBA.Infrastructure.Tests --filter "Category=LiveOwnChannel"
Remove-Item Env:FP_OWN_CHECK_KEY
```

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
   - set `FormatPredictor__Source=YouTubeApi`;
   - set `FormatPredictor__Enabled=true`;
   - leave `DerivedMetricsApproved=false`;
   - check `YOUTUBE_API_KEY` is set.
   Then `docker compose up -d api`.
4. **Dry day.** Evidence that the gate holds on the real host before anything can be collected:
   - the status report shows `Source=YouTubeApi` and approval off;
   - the day's pass record shows discovery stopped as `NotApproved`;
   - the ledger has no rows.

### 6.3 Ramp, then the week (owner's go-ahead for each switch)

Each switch is made after that day's pass has finished, then `docker compose up -d api`. The new settings take effect at the next Pacific day.

1. Set `DerivedMetricsApproved=true` and `ApprovalReference` to YouTube's case reference, with day 1's ramp settings.
2. After day 1, read the report and Google's count. Stop if any point of Q26 failed.
3. Day 2's settings, labelling on if Q29 allows. After day 2, read the model cost per video from OpenRouter.
4. Full settings. The measured week starts at the next Pacific day.

### 6.4 During the week

- **Daily, about 10 minutes:**
  - read the `LiveWeek` block;
  - read Google's count (O5);
  - check that the day's real uploads went out.
  I can do the first and third over SSH and report them in one line.
- **Miss rules.** Slice 3's settings for partial batches (`VanishAfterMisses`, `MinHoursBetweenMisses`) are tuned from the measured omission rates. A change is a setting, needs the owner's go-ahead, and is made after a finished pass.
- **Kill switch:** `FormatPredictor__Enabled=false`, then `docker compose up -d api`. Stored data stays under its retention rules, so turning off deletes nothing early.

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
- `Features/FormatPredictor/Queries/LiveWeekStatusReader.cs`
- tests: `YouTubePublicChannelDataSourceTests.cs`, `OwnChannelLiveCheck.cs`, `LiveOwnChannelFactAttribute.cs`, `CollectorPassRunTests.cs`, `LiveWeekStatusTests.cs`
- the migration, plus `scripts/migrate-add-format-predictor-live.sql`

**Part A, changed:**
- `PublicChannelDataSourceFactory.cs`
- `FormatPredictorOptionsValidator.cs`
- `PublicChannelErrorCodes.cs` (`Misconfigured`), and every step that switches on codes
- `SplittingBatchCaller.cs` (no splitting on `Misconfigured`)
- `MeteredPublicChannelDataSource.cs` and `IQuotaGuard`/`QuotaGuard` (the two counts)
- `QuotaLedgerEntry.cs`, `QuotaCallOutcome.cs`
- `FormatPredictorCollectorService.cs` (pass record, outer catches)
- the status DTOs and handler
- `docker-compose.prod.yml` (the settings in 4.1)

**Part B:** no code. The report is a file kept out of git.

Nothing in publishing, OAuth or existing analytics changes. The compose file is shared, but only gains new lines for this feature.

## 8. Questions this slice settles

From earlier plans, where they were marked "confirm in slice 6":

| Question | Settled by |
| --- | --- |
| Partial-batch pattern; empty list vs not-found error for an all-missing batch | Own-channel check (form of the answer), Part B (rates) |
| A deleted video and a private video look the same | Part B |
| Uploads list not-found for a channel with no public videos | Part B |
| Discovery yield and how fast formats fill | Part B |
| Quota at full scale | **Projected** from the week, not measured |
| Reasoning tokens in the labeller's cost | Part B, ramp day 2 |
| Duration rounding | Own-channel check |

## 9. Risks

1. **Approval may take weeks, or be refused.** Part A doesn't wait for it. A refusal, or "no" to question 1, ends live collection by this route (section 6.1).
2. **Publishing shares the shared pool.** Its metadata calls and the analytics poller spend from the same 10,000 units; uploads no longer do. The predictor's budget is 4,000. A Google `quotaExceeded` closes the predictor's bucket for the day, as built. Google's own daily count (O4, O5) is the only reliable check, because publishing doesn't log Google's reason when a call fails.
3. **Discovery may yield too little.** 100 searches a day, most hits too old or too big. The week measures it. Filling 2,000 channels could take months; a quota increase is an owner decision already in the application.
4. **The own-channel check bypasses the gate.** It is kept to a test that is skipped unless the key is given to that one process. Its channel is pinned, it refuses any channel but the owner's, and it stores nothing.
5. **The API key in a URL.** Handled in section 3 and tested; the key is restricted to one API (O2).
6. **No result before about 78 days** after the first enrolment (slice 5's finding). The week proves collection, not odds.
7. **Older code:** the endpoints have no sign-in or rate limit. The host is on the owner's private network.
