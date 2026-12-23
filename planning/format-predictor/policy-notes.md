# Format Predictor: YouTube policy and quota notes

Read on 2026-12-22 from Google's own pages. Page dates as served:

- Developer Policies: https://developers.google.com/youtube/terms/developer-policies (server date 2026-11-06)
- Additional policies for derived metrics and data storage: https://developers.google.com/youtube/terms/derived-metrics-policy (last updated 2026-09-14)
- Quota costs: https://developers.google.com/youtube/data/determine_quota_cost (server date 2026-12-03)
- Data API revision history: https://developers.google.com/youtube/data/revision_history (latest entry 2026-12-21)
- `videos.batchGetStats` reference: https://developers.google.com/youtube/data/reference/rest/v3/videos/batchGetStats (server date 2026-12-03)

This is an engineer's reading, not legal advice. Where a rule is unclear, the design takes the stricter reading and the question goes into the audit application.

## 1. The handoff's table, checked

| Handoff reading | Verdict | What the text says |
| --- | --- | --- |
| Other channels' stats kept 30 days at most, then refresh or delete | **Correct** | III.E.4: non-authorized data may be stored "not longer than 30 calendar days", then deleted or refreshed. It gives an example: no storing another channel's subscriber count past 30 days without the owner's authorization. |
| Data combined only across channels with the same owner | **Correct, and there is a second rule** | III.E.2 has two clauses. (a) Aggregate only across channels under the same content owner, viewable only by that owner. (b) Never aggregate API data "to gain insights into YouTube's usage, revenue, or any other aspects of YouTube's business." The handoff names only (a). See section 2. |
| New scores may not be derived | **Correct** | III.E.4: clients must not "access or use API Data to create new or derived data or metrics", and anything not from YouTube shown next to API data needs a clear "not from YouTube" disclosure. |
| Approved, audited analytics clients may keep stats and derived metrics up to 36 months | **Correct** | The derived-metrics page amends III.E.4.b, c and d for accepted clients: statistics from statistical endpoints (views, likes, subscribers, comments) and derived metrics may be stored up to 36 calendar months. |
| Titles, channel names, descriptions, comments stay on the 30-day rule | **Correct** | Same page: "video titles, creator names, descriptions, and comment text" must still follow the 30-day refresh-and-delete rule. |
| No scraping, no use of scraped data | **Correct** | III.E.6. It also bans *obtaining* scraped YouTube data, which matters for any licensed-data fallback: a provider that scrapes is off limits. |
| One API project per client | **Correct, plus one more rule** | III.D.1: exactly one project per client. The same section says API credentials must not be embedded in open-source projects. This repo is public, so the public-lookup API key lives in user secrets or the DevSecrets vault, never in a committed file. |

## 2. Points that change the design

### 2.1 The "insights into YouTube" clause: ask, but unlikely to block

III.E.2(b) bars aggregating API data to learn about YouTube's usage or business. A study that pools 2,000 unrelated channels to learn which formats succeed on YouTube is exposed to this clause. Approval doesn't obviously lift it:

- The derived-metrics amendment names only the storage clauses (III.E.4.b, c, d) and the derived-metrics ban. It does not mention III.E.2 at all.
- It does allow "Gamification and Leaderboards": "rank channel performance or track views between different channels for the purpose of comparison or historical analysis". That is the strongest argument that cross-channel comparison is allowed for approved clients.
- It also allows "Content Categorization and Tagging": our own sub-genre tags on videos and channels, as long as they are clearly ours and don't replace YouTube's categories. The format labels fit this.

- Its other showcase examples are cross-owner too: 36-month growth curves "of different creators", influence scores for ranking channels, vetting lists of influencers. That is the business model of sites such as Social Blade, which states it uses YouTube's API.

A policy whose own examples compare channels of different owners can't sensibly forbid comparing channels of different owners. The likelier target of III.E.2(b) is estimating YouTube itself: its total usage or revenue. **Revised reading (2026-12-22): approval most likely covers this feature** (moderate confidence, not verified). The application still asks the question so the answer is on record, but approval of the use case alone is enough to switch on live collection (owner decision, 2026-12-22).

An earlier draft of these notes called this clause the biggest risk. That reading didn't test the clause against the amendment's own examples, and it was wrong to rank it first. The open risk is different: whether YouTube approves a one-person, private-network app at all (Unknown).

### 2.2 Deleted videos and vanished channels

III.E.4 requires that stored data stays consistent with YouTube and that clients check every 30 days that stored videos haven't been deleted. The handoff wants channels that disappear kept as outcomes.

The design keeps that information without keeping YouTube's data:

- When a video or channel stops resolving, it's marked vanished and the raw statistics we hold for it are deleted at the next hourly retention run.
- What survives is *our* derived outcome for the channel (for example "failed: no upload after day 21", or "success at 1,000 views"), stored as a derived metric under the 36-month allowance.
- The application asks whether this reading is acceptable.

### 2.3 IDs are not named in the 36-month allowance

The allowance names "statistical data" and "derived metrics". It doesn't say whether channel and video IDs may be kept for 36 months, and every long-term row is keyed on them. The design keeps the IDs, because without them no history can be joined, and puts the question in the application. If the answer is no, IDs get replaced by keyed hashes on day 30. The tables are built so that change touches one column per table.

### 2.4 Our numbers must be visibly ours

The derived-metrics page says: "You must distinguish these metrics from metrics sourced from API Data." Every derived figure in the UI and the API carries a `source: "ours"` marker and a visible label. This matches the handoff's own rule.

### 2.5 The audit needs a reviewer to reach the app

Section H: on request, YouTube can ask for "account(s) necessary to access all features" of the in-production client. PBA is reachable only inside your private network, and its endpoints have no sign-in. You'll need to decide how a reviewer gets in before you submit (see the questions in `claude-interview.md`).

### 2.6 Where the application goes

Section III.L says the derived-metrics allowances apply to "audited developers with analytics use cases that have explicitly applied ... through the standard quota extension request form (starting June 01, 2026)". The derived-metrics page says to pick "Section 5: Use Cases, API Integration, and Feature Implementation", then "Analytics & Reporting". That matches the handoff's link and use case.

## 3. Quota: the handoff's table is out of date

### 3.1 What changed in 2026

- **June 1, 2026:** `search.list` and `videos.insert` moved to their own quota buckets. Each defaults to 100 calls a day at 1 unit per call. Everything else shares the 10,000-unit bucket. Daily reset is midnight Pacific.
- **`videos.batchGetStats` (new):** its own bucket of 10,000 calls a day and 600 a minute. Up to 50 video IDs per call. It returns publish time, duration, views, likes and comments, and no titles. Public videos need only an API key.

### 3.2 What this means for the existing app

The code says an upload costs 1,600 of the shared 10,000 units (`YouTubeUploadPacer`, `YouTubeConnector`, `YouTubePublishingOptions`). Since June 1, 2026, that's no longer true. Uploads have their own bucket. This plan doesn't touch publishing. The stale comments, and the possibly over-tight upload budget, are listed as a separate follow-up.

On the shared 10,000 units, publishing still uses metadata updates, thumbnails, playlist inserts and the connector's 1-unit channel check. The daily analytics poller adds a few units. The predictor's budget leaves room for all of these.

### 3.3 Revised daily estimate at 2,000 tracked channels

| Call | Bucket | Daily use |
| --- | --- | --- |
| `channels.list`, 50 IDs per call | shared | 40 units |
| `playlistItems.list`, one per channel still inside its observation window | shared | up to 2,000 units |
| `videos.list` for **new** videos only (made-for-kids, category, title for labelling) | shared | about 20–60 units |
| `videos.batchGetStats`, about 15 videos per channel | own bucket | about 600 calls of 10,000 |
| `search.list` for discovery | own bucket | up to 100 calls |
| **Shared bucket total** | | **about 2,100 of 10,000** |

The handoff estimated 2,640 shared units. Moving daily stats to `batchGetStats` cuts that, and it supplies the publish date and duration the current client lacks.

**Unverified:** whether the Google .NET SDK in use (`Google.Apis.YouTube.v3` 1.75.0.4207) exposes `batchGetStats`. Newer packages exist up to 1.79.0.4355. If none of them has it, the public client makes that one call over plain HTTP behind the same interface. This gets checked in slice 1 before any code depends on it.

### 3.4 Discovery is the real bottleneck

`search.list` allows 100 calls a day, each returning up to 50 videos. Most date-ordered results come from channels that are too old or too big. How many enrollable new channels a day this yields is unknown until it runs live in slice 6. With 40 formats × 50 channels = 2,000 enrolments, filling the cohort could take weeks or months. The plan records the yield per query, so the rate can be reported rather than guessed.

## 4. View-count changes (never compare across these)

| Date | Change | Source |
| --- | --- | --- |
| 2025-03-31 | Shorts views count every start or replay, with no minimum watch time | Revision history |
| 2026-08-27 | Public views count from the first frame for every format: long-form, Live, Shorts. Engaged views are unchanged. Some third-party write-ups say August 24. The design uses YouTube's own date. | Revision history, 2026-08-27 entry |
| 2026-11-16 | Public view counts include co-views (several people watching one TV) | Revision history, 2026-11-16 entry |

These go into a config list of "view-count epochs". An outcome whose 14-day window crosses an epoch boundary is flagged, and B0/B1 never pool across epochs without saying so. Live collection can't start before approval, so in practice every live row will fall in the post-2026-11-16 epoch, unless YouTube changes the count again.

## 5. "Likely Short"

The API has no Shorts flag. The design uses duration ≤ 180 seconds, because Shorts can be up to three minutes long. **Moderate confidence** in that limit; check it in slice 3.

The handoff asks to measure how often this guess is wrong. On other people's channels that can't be done within the rules. The only official signal is the YouTube Analytics API's content-type dimension (`creatorContentType`), and it works only for channels you own. **Moderate confidence** that the dimension exists in this form; check it in slice 3. So the error rate can be measured on your own channels only: a small and unrepresentative sample. The results page will say so.

### 2.7 Labelling: titles sent to a language-model provider (re-read for slice 4, 2026-12-23)

The second read promised below is done. The Terms of Service and the derived-metrics policy were read in full; the Developer Policies word for word up to III.I, the rest in summary.

- **Sending titles out** is neither expressly allowed nor expressly barred. The Terms make us answer for "those acting on your behalf" keeping API Data secure (section 8), and the privacy policy must say how data is shared with third parties (section 7). Reading: the provider counts as acting on our behalf, so it must be bound to confidentiality and security terms, and the privacy policy must name it. OpenRouter's account settings for provider logging and training must be checked, and set to the strictest option, before any live title is sent. **Moderate confidence.**
- **Storing our label** is derived data. III.E.4.h(ii) bars "new or derived data or metrics" from API Data unless allowed. The derived-metrics policy allows "Content Categorization and Tagging" when the tags are additive, never replace YouTube's category, and are shown as ours. So live labelling waits for `DerivedMetricsApproved`, which the code enforces.
- **The title** stays on the 30-day text clock (deleted at 29 days with the safety margin). Labels, hand-check items and logs never store or print a title or raw model output. The hand-check page reads the title live, so an item's title disappears on schedule too.
- **Open risk found while building:** the app's shared OpenRouter client writes the body of a failed reply to the log. If a provider's error echoes the input, a title could reach the log through that path. Settle this before live labelling.

The audit draft's question 4 now states this reading.

## 6. Out of scope for slices 0–2, noted for later

- **Slice 4:** done; see 2.7.
- **Fallback provider:** no licensed provider is proposed yet. Any candidate must show it doesn't scrape (III.E.6 bans obtaining scraped data), and its terms must allow derived metrics.
