# Format Predictor: implementation plan, slice 6 (live collection)

Revision 1, 2026-12-23. Draft for the owner's review.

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
| **A. Build** | The live client for the five YouTube calls, its wiring behind the approval gate and the quota meter, a one-off check against the owner's own channel, and a live-week report | Nothing beyond plan approval |
| **B. Run** | Deploy, turn the switches on, a two-day ramp, then the measured week | YouTube's approval, plus the owner's go-ahead for each deploy and switch |

Each part ends with a stop for the owner's review: Part A with a pull request and the own-channel check's report, Part B with the week's report.

**What Part A can't show.** Whether discovery finds enough young channels, how fast formats fill, and whether a full week stays within quota. Only Part B shows these.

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
| `videos.batchGetStats` | Own bucket: 10,000 calls a day and 600 a minute; up to 50 IDs; an API key is enough for public videos; "invalid, missing, or inaccessible video IDs are omitted from items rather than failing the batch" | Unchanged, and the omission rule slice 3 assumed is now **Verified**. The quota cost page no longer lists this method; its own reference page does. |
| Daily reset | Midnight Pacific | Unchanged; the ledger already keys quota days on Pacific time |
| Derived metrics, once approved | Statistics and derived metrics may be kept up to 36 months; titles and other text stay under the 30-day rule; ranking and comparing channels is allowed | Unchanged |
| Same-owner aggregation (III.E.2) | The derived-metrics policy still doesn't say whether approval lifts it | Still question 1 in the application. Part B doesn't start until YouTube answers it (section 6.1). |
| One project per client (III.D.1) | "exactly one (1) API Project" | The API key must belong to the project PBA already uses (owner check O2) |

No page shows a "last updated" date, so the next slice re-reads them again.

## 2. Owner decisions

**Q25, decided 2026-12-23: own-channel check before approval.** The owner chose to allow one check that reads only his own channel (@matthewkruczek), stores nothing and touches no other channel. It departs from the handoff's "run everything on synthetic fixtures" until approval, and only for this check. Section 4 says how it is kept to his channel.

The proposals below have defaults; the owner can accept them all or change any:

- **Q26. The measured week.** Seven consecutive Pacific quota days at full settings, after the ramp. Every day must meet all of these:
  - zero `quotaExceeded` answers from Google on any PBA call, the predictor's and publishing's alike;
  - the predictor's ledger within its own budgets in every bucket;
  - no publishing failure caused by quota;
  - retention healthy;
  - every hourly collector pass completed or stopped by its own rules, not crashed.

  A failed day restarts the count. Ramp days don't count.
- **Q27. The ramp.** Two days before the measured week:
  - **Day 1:** search 10 calls, shared 500 units, labelling off.
  - **Day 2:** search 50 calls, shared 2,000 units, labelling on with a cap of 200 calls, to measure the language model's cost, reasoning tokens included (slice 4 left that **Unverified**).

  Then the full settings: search 90, shared 4,000, labelling 2,000 a day. These are settings, so the ramp needs no code.
- **Q28. Labelling in Part B.** Labelling turns on only if YouTube's answer to application question 4 (titles sent to a language-model provider) is yes. If it is no, labelling stays off, story type isn't available, and slice 7 is re-planned.
- **Q29. The real hand check** (slice 4's 85% gate) is the owner's own action. It happens once at least 100 enrolled channels each have a labelled real video, because the 100-item draw takes one video per channel. It gates slice 7, not slice 6.

## 3. Part A, step 1: the live client

**New:** `YouTubePublicChannelDataSource : IPublicChannelDataSource` in `PBA.Infrastructure/Services/FormatPredictor`.
- It is its own `YouTubeService`, built with an API key and no OAuth.
- It is separate from `YouTubeApiClient`, which uses the owner's token and `Mine = true`. The handoff says that one must not be used for public lookups.
- SDK: the pinned `Google.Apis.YouTube.v3` 1.75.0.4207, which has `VideosResource.BatchGetStats` (Verified in slice 3).

| Method | Call | Mapping |
| --- | --- | --- |
| `SearchVideosAsync` | `search.list`, part `snippet`, `type=video`, `order=date`, `q`, `publishedAfter`, `maxResults=50`, `pageToken` | Each item becomes `SearchHit(videoId, snippet.channelId)`. Items without a video ID are skipped and counted. |
| `GetChannelsAsync` | `channels.list`, parts `snippet,statistics,contentDetails`, up to 50 IDs | `ChannelFacts`: `snippet.publishedAt`; subscribers null when `hiddenSubscriberCount`; `videoCount`; `relatedPlaylists.uploads`. Missing channels are left out. |
| `GetUploadsPageAsync` | `playlistItems.list`, part `contentDetails`, `maxResults=50` | `UploadItem(videoId, contentDetails.videoPublishedAt)`. The video's own time, as slice 0 required, never the item's `publishedAt`. An item with no `videoPublishedAt` (a private or removed entry) is skipped and counted. |
| `GetVideoStatsAsync` | `videos.batchGetStats`, parts `id,snippet,statistics,contentDetails`, up to 50 IDs | `VideoStats`: `snippet.publishTime`, duration, views, likes, comments. Counts arrive as strings; a missing like or comment count becomes null. |
| `GetVideoDetailsAsync` | `videos.list`, parts `snippet,status`, up to 50 IDs | `VideoDetails(id, snippet.title, status.madeForKids, snippet.categoryId)` |

**Duration.** `batchGetStats` returns a duration like `"3.5s"`, and the record holds whole seconds. The default rounds **up**, so a video just over a length boundary is never counted under it. The own-channel check compares this with `videos.list`'s duration for the same videos and the default is changed if they disagree. This matters for the "likely Short" guess.

**Errors.** Each failure is mapped to the existing codes:

| Google answer | Code |
| --- | --- |
| 403 `quotaExceeded` | `QuotaExceeded` (closes the bucket for the day, as built) |
| 403 or 429 `rateLimitExceeded`, `userRateLimitExceeded` | `RateLimited` |
| 404 `playlistNotFound`, `channelNotFound`, `videoNotFound` | `NotFound` |
| anything else, timeouts and network errors included | `Upstream` |

Cancellation passes through unchanged.

**The key never leaves memory.** The API key travels in the request's query string. The client must:
- never log a request URL;
- keep the key out of every error message it builds;
- not use the app's logged `HttpClient` pipeline.

A test sends errors through the client and checks that no log line or error text contains the key.

**Tests** (new `YouTubePublicChannelDataSourceTests`):
- A fake HTTP handler, passed to the SDK through its initializer's `HttpClientFactory`, returns hand-written JSON shaped like each reference page. All IDs are `FIXTURE_`. No real response is recorded or committed.
- Covered: every mapping above; hidden subscribers; skipped items; string counts; rounding of durations; every error code; an empty batch; cancellation; the key never appearing in logs.
- Each new test is broken once on purpose and shown to fail.

## 4. Part A, step 2: wiring and the own-channel check

**Wiring.** `PublicChannelDataSourceFactory` builds `YouTubeApi` as `ApprovalGated(Metered(YouTubePublic))`, as slice 1 planned, with the gate outside so an unapproved call reserves nothing.

The startup validator stops rejecting `YouTubeApi`. Instead it requires `Publishing:YouTube:ApiKey` whenever the source is `YouTubeApi`.

Tests:
- With the live source but no approval, every one of the five calls returns `NotApproved`, reserves no quota and sends no HTTP request. The fake handler fails the test if it is called.
- With approval and a reference, each call goes through the meter and reserves its cost.
- The fixture path is unchanged.

**The own-channel check (Q25)** is a test, not app code. So nothing in the running app can reach YouTube outside the gate.
- `OwnChannelLiveCheck` in the Infrastructure tests carries the `LiveOwnChannel` trait. It is skipped unless two environment variables are set: the key and the owner's channel ID.
- It calls the live client directly, which is the one deliberate bypass of the gate, and it lives only in a test that never runs by default.
- **Kept to the owner's channel:**
  - the search adds `channelId` = the owner's channel, so only his videos come back;
  - it asks for no other channel;
  - it fails, and reports nothing, if any returned channel ID differs from his.
- **Stores nothing.** It writes one summary to a path outside the repository: counts, yes/no answers, field names, and his own video IDs only where a question needs them. No database is involved.
- **Answers it gives:**
  1. every mapped field arrives as the mapping expects;
  2. how `batchGetStats` and `videos.list` treat a made-up ID, and a batch of only made-up IDs (empty list or not-found error, still **Unverified** in slice 3);
  3. what a made-up playlist ID returns;
  4. whether the uploads list's count matches the channel's video count;
  5. whether `batchGetStats` and `videos.list` agree on durations (decides the rounding);
  6. how subscriber counts are rounded;
  7. what the check spent per bucket.
- **Cost:** under 20 shared units, 1 search call and a few `batchGetStats` calls. Its spend doesn't go through the ledger, because the ledger is the collector's.
- **Not answerable here:** whether a deleted video and a private one look the same. An API key can't see the owner's private videos either. Part B measures it.

## 5. Part A, step 3: the live-week report

The status report (`GET /api/format-predictor/status`) shows today's quota and the current funnel. Proving a week needs history and rates it doesn't keep.

**Ledger.** `QuotaLedgerEntry` gains two counts:
- `Requested`: IDs asked for in a batch call;
- `Returned`: IDs that came back.

Both are null for calls that aren't batches. They come in a migration and `scripts/migrate-add-format-predictor-live.sql`. The meter fills them on success. The rows follow the ledger's existing retention.

**New block on the status report: `LiveWeek`.** For each of the last 7 quota days:

| Figure | From |
| --- | --- |
| Use per bucket against our budget and Google's limit | ledger |
| Calls by outcome: succeeded, failed, quota exceeded, rate limited, refused | ledger |
| Batch omission rate: returned ÷ requested, for `batchGetStats` and `videos.list` | ledger |
| Search calls, hits, new channels found, channels enrolled | ledger and the existing funnel |
| Enrolled per format, against the 50 target | existing funnel |
| Labelling calls and model cost | existing labelling block |
| A `day passed` yes/no against Q26 | all of the above, plus retention health |

Publishing's own quota errors aren't in the ledger. A day's `day passed` can only cover the predictor. The runbook adds a daily log check for publishing (section 6.4), and the report says so beside the figure.

**Tests:** the per-day figures on a planted ledger, with the Pacific day boundary, empty days, and a day failing each rule. Each test is broken once on purpose.

**Measured in Part B, not built now:** coverage of day-14 readings (Q18's 80%), the share of enrolled channels posting fewer than 3 videos, and how fast formats fill. These come from the slice 5 results page once channels resolve, so the week's report quotes them; slice 5 needs no change.

## 6. Part B: the run (after approval)

Nothing in this section happens without YouTube's approval and the owner's go-ahead at each step. It is a runbook, not code.

### 6.1 Before anything is deployed

The owner:
- **O1.** Records YouTube's approval and its written answers to the five application questions in `policy-notes.md`:
  - If question 1 (combining channels with different owners) is answered no, Part B stops. The handoff's fallback is a licensed data provider, which would need its own plan.
  - If question 3 (keeping IDs) needs hashing, Part B stops and the plan is revised.
  - Question 4 decides labelling (Q28).
- **O2.** Confirms the API key belongs to the Google Cloud project PBA already uses for YouTube (III.D.1).
- **O3.** Approves the deploy.

### 6.2 Deploy (owner's go-ahead)

1. Check tzdata in the API image.
2. Apply, in order:
   - `migrate-add-format-predictor.sql`
   - `-tracking.sql`
   - `-labelling.sql`
   - `confirm-format-ratings.sql`
   - `-results.sql`
   - `-live.sql`
3. On the Mac Mini, set in the host's `.env`:
   - the API key;
   - `FormatPredictor__Source=YouTubeApi`;
   - `FormatPredictor__Enabled=true`;
   - `FormatPredictor__DerivedMetricsApproved=false` for now.
   Then restart the API.
4. **Dry day.** The status report must show every call refused as `NotApproved`, no ledger rows, and retention healthy. This proves the gate on the real host before anything can be collected.

### 6.3 Ramp, then the week (owner's go-ahead for each switch)

1. Set `DerivedMetricsApproved=true` and `ApprovalReference` to YouTube's case reference, with day 1's ramp settings. Restart.
2. After day 1, read the report. Stop if any rule in Q26 failed.
3. Day 2's settings, labelling on if Q28 allows. Restart. After day 2, read the model cost per video.
4. Full settings. The measured week starts at the next Pacific midnight.

### 6.4 During the week

- **Daily, about 10 minutes:**
  - read the `LiveWeek` block;
  - search the API log for `quotaExceeded` on publishing calls;
  - check the day's publishing jobs (`YouTubeUploadPacer`) ran.
  I can do these over SSH and report them in one line.
- **Miss rules.** Slice 3's settings for partial batches (`MissRule`) are tuned from the measured omission rates. A change is a setting, needs the owner's go-ahead, and restarts the week's count only if a day fails.
- **Kill switch:** `FormatPredictor__Enabled=false` and a restart. Stored data stays under its retention rules, so turning off deletes nothing early.

### 6.5 The week's report

Written to `planning/format-predictor/slice-6-live-week-report.md`. It holds only aggregate numbers, no channel IDs or titles, because the repository is public. It covers:
- each day's pass or fail and why;
- spend per bucket;
- omission rates;
- discovery yield per query;
- enrolment per format;
- labelling cost;
- which "to confirm in slice 6" questions it answered (listed in section 8);
- the days still needed before results can resolve: 78 days from enrolment, slice 5's finding.

## 7. Files

**Part A, new:**
- `Services/FormatPredictor/YouTubePublicChannelDataSource.cs`, plus a partial file for the error mapping if it passes 400 lines
- `tests/.../YouTubePublicChannelDataSourceTests.cs`
- `tests/.../OwnChannelLiveCheck.cs`
- `tests/.../LiveWeekStatusTests.cs`
- the migration, plus `scripts/migrate-add-format-predictor-live.sql`
- `Features/FormatPredictor/Queries/LiveWeekStatusReader.cs`

**Part A, changed:**
- `PublicChannelDataSourceFactory.cs`
- `FormatPredictorOptionsValidator.cs`
- `MeteredPublicChannelDataSource.cs` (fills the two counts)
- `QuotaLedgerEntry.cs`
- the status DTOs and handler
- `appsettings.json`: none expected; the source stays `Fixture`

**Part B:** no code; the report file only.

Nothing in publishing, OAuth or existing analytics changes. Publishing is only read, in the daily log check.

## 8. Questions this slice settles

From earlier plans, where they were marked "confirm in slice 6":

| Question | Settled by |
| --- | --- |
| Partial-batch pattern; empty list vs not-found error for an all-missing batch | Own-channel check (form of the answer), Part B (rates) |
| A deleted video and a private video look the same | Part B |
| Uploads list not-found for a channel with no public videos | Part B |
| Discovery yield and how fast formats fill | Part B |
| Quota at full scale | Part B, the measured week |
| Reasoning tokens in the labeller's cost | Part B, ramp day 2 |
| Duration rounding | Own-channel check |

## 9. Risks

1. **Approval may take weeks, or be refused.** Part A doesn't wait for it. A refusal, or "no" to question 1, ends live collection by this route (section 6.1).
2. **Publishing shares the shared bucket.** The predictor's budget is 4,000 of 10,000 units, leaving 6,000 for publishing and the analytics poller. A Google `quotaExceeded` closes the predictor's bucket for the day, as built. The daily log check watches publishing.
3. **Discovery may yield too little.** 100 searches a day, most hits too old or too big. The week measures it. Filling 2,000 channels could take months; a quota increase is an owner decision already in the application.
4. **The own-channel check bypasses the gate.** It is kept to a test that never runs by default, needs two environment variables, refuses any channel but the owner's, and stores nothing.
5. **The API key in a URL.** Handled in section 3 and tested.
6. **No result before about 78 days** after the first enrolment (slice 5's finding). The week proves collection, not odds.
7. **Older code:** the endpoints have no sign-in or rate limit. The host is on the owner's private network.
