# Draft: YouTube API audit and quota extension application

**Status: draft for the owner. Do not submit from code or by an agent.** Only the owner submits this, at https://support.google.com/youtube/contact/yt_api_form. Choose "Section 5: Use Cases, API Integration, and Feature Implementation", then "Analytics & Reporting". That is the route the derived-metrics policy names for accepting its amendment.

Fields marked **[OWNER]** need facts only the owner has. Leave personal contact details out of this file: the repository is public.

Google's form changes, and its exact field list couldn't be read without signing in. The answers below cover what it asks in substance. Map them onto the live form when you fill it in.

---

## 1. Applicant and API client

- **Organization / developer name:** [OWNER]
- **Contact email:** [OWNER] (enter it on the form only, not in this file)
- **Google Cloud project ID and number:** [OWNER]. This must be the one project PBA already uses for YouTube uploads and analytics. Policy III.D.1 allows one project per client, and no second project will be created.
- **API client name:** Personal Brand Assistant (PBA)
- **Client type:** a self-hosted web application with one operator. It runs on the owner's own server and is reachable only on the owner's private network. It has no public sign-up and no other users.
- **Source code:** public on GitHub at https://github.com/MCKRUZ/PersonalBrandAssistant. No API credentials are stored in the repository (III.D.1). Keys live in the host's secret store.

## 2. What PBA does today with YouTube

- Uploads the owner's own videos to the owner's own channel (`videos.insert`, `videos.update`, `thumbnails.set`), with OAuth consent from the owner.
- Reads the owner's own channel statistics daily and runs YouTube Analytics reports for the owner's channel. These are authorized data, shown only to the owner.

## 3. The new feature this application is for

**Name:** Format Predictor

**Plain description:** The owner plans to start new YouTube channels. Before choosing a content format (for example narrated story Shorts, or long-form explainers), the owner wants an honest estimate of how often a brand-new, small channel in that format reaches a typical video of 1,000, 10,000 or 100,000 views within 14 days. The estimate must come with a range and a sample size.

**How it works:**

1. **Discovery.** `search.list`, ordered by date, finds recently published videos for a fixed list of about 40 format queries. The query, order, result rank and time are recorded for every channel found.
2. **Enrolment.** `channels.list` checks each channel against fixed rules: under 120 days old, under 25,000 subscribers, at least 3 public uploads. View counts are never used to decide enrolment, so the sample isn't biased toward winners. Rejections are recorded with the reason.
3. **Tracking.** For up to about 2,000 enrolled channels, PBA reads new uploads (`playlistItems.list`) and daily public statistics (`videos.batchGetStats`) for each channel's first 60 days plus 14.
4. **Labelling.** PBA assigns its own format tag to each video (for example "folded-paper story Short"). These tags are additive, shown as PBA's own, and never replace YouTube's categories.
5. **Derived metrics.** For each format, PBA computes the share of enrolled channels whose median video reached each view level by day 14, with a 90% range and the sample size. Every figure is labelled as calculated by PBA, not by YouTube.
6. **Audience.** One person, the owner, sees the results. They are not published, sold or shared.

**Why it fits the derived-metrics policy:** it is an analytics use case. It creates custom channel scores from independently computed ratios (policy category 1), assigns its own content tags (category 3), and compares channel performance for analysis (category 5).

## 4. API methods and expected daily usage

| Method | Bucket | Expected daily use |
| --- | --- | --- |
| `search.list` | search bucket | up to 100 calls (the default) |
| `channels.list` | shared bucket | about 40 units |
| `playlistItems.list` | shared bucket | up to about 2,000 units |
| `videos.list` (new videos only) | shared bucket | about 20–60 units |
| `videos.batchGetStats` | batch-stats bucket | about 600 calls |
| Existing upload and analytics use | upload and shared buckets | unchanged |

**Quota increase requested:** [OWNER DECISION]. The design fits the default allocations; the shared bucket peaks near 2,100 of 10,000 units. A higher `search.list` limit (for example 500 calls a day) would shorten the time to fill the sample from months to weeks. Request it only if that time matters to you.

PBA keeps its own ledger of these calls and stops for the day before its configured ceiling, leaving headroom for publishing. If YouTube returns `quotaExceeded`, collection halts until the next Pacific-time day.

## 5. Data storage and retention

| Data | Kept for | Basis |
| --- | --- | --- |
| View, like and comment counts; subscriber and video counts | up to 36 months | derived-metrics amendment to III.E.4.b–d |
| PBA's derived metrics (format tags, per-channel outcomes, per-format rates, predictions) | up to 36 months | same amendment |
| Publish time, duration, made-for-kids flag, category, channel creation date | Kept only while re-fetched at least every 30 days; otherwise deleted | III.E.4 refresh-or-delete |
| Video titles, channel names, descriptions | 30 days, then deleted or refreshed | III.E.4, as kept by the amendment |
| Comment text | never collected | |
| Audiovisual content, transcripts | never collected | III.E.1 |
| Channel and video IDs | see question 3 below | |

Statistics kept beyond 30 days are kept only while PBA re-confirms, at least every 30 days, that the video or channel still exists. When it's gone, its statistics are deleted. By design, a retention job runs hourly and enforces every limit in code, one day inside each limit, with automated tests, and collection refuses to run if the retention job has failed or fallen behind. (Owner: submit this after slice 1 is built, so the statement describes running code.) If authorization is withdrawn, or the use case is refused, all non-authorized data is deleted within 30 days.

## 6. Display

- Derived figures are visibly marked as PBA's own and shown apart from YouTube figures.
- Historical statistics are shown with their capture date.
- Raw API data is never relabelled as a score.
- Comparisons are framed as analysis, never as rivalry between channels.

## 7. Reviewer access (Section H)

[OWNER DECISION] PBA runs on a private network with no public sign-in. Options to offer the reviewer:

- a recorded walkthrough of every screen that uses YouTube data, plus
- on request, a temporary reviewer account through a time-limited access method you control.

## 8. Questions for YouTube

Please answer these in writing.

1. **Cross-owner aggregation.** Policy III.E.2 allows aggregation only "across channels under the same content owner" and forbids aggregation "to gain insights into YouTube's usage, revenue, or any other aspects of YouTube's business." The derived-metrics policy allows ranking and comparing channels, and amends III.E.4.b–d, but doesn't mention III.E.2. Once accepted, may PBA combine per-channel outcomes from channels with different owners into a per-format success rate that only the PBA operator sees? If not, which form of the analysis, if any, is permitted?
2. **Outcomes for removed content.** III.E.4 requires checking every 30 days that stored videos haven't been deleted. When a tracked channel or video disappears, PBA would delete its raw statistics but keep its own derived outcome for that channel (for example "stopped uploading by day 21"). Is keeping that derived outcome allowed under the 36-month allowance?
3. **Identifiers.** May channel and video IDs be stored for the 36-month period as keys for the stored statistics and derived metrics? If not, is a one-way keyed hash of the ID acceptable?
4. **Third-party labelling.** To assign its own format tags, PBA would send each video's title, length, made-for-kids flag and YouTube category to a language-model provider, one video per request, through a router service acting on PBA's behalf ([OWNER: name the provider and confirm its data-retention and training terms before stating them here]). Our reading of the Terms (section 8, "those acting on your behalf") is that this is allowed if the provider is bound to keep the data confidential and secure and our privacy policy names it. The tags are additive, shown as PBA's own and never replace YouTube's category; titles are still deleted after 30 days and are never stored with the tags. Is this reading correct? If not, PBA will tag from non-text fields only.
5. **Short detection.** Is there an approved way to tell whether a public video is a Short, other than its duration?

## 9. Things the owner should confirm before submitting

- [ ] The Cloud project number matches the one PBA's YouTube credentials use.
- [ ] A privacy policy URL and terms-of-service URL exist, if the form requires them for a single-operator client. [OWNER]
- [ ] The reviewer-access option in section 7 is decided.
- [ ] The quota-increase decision in section 4 is made.
- [ ] Nothing in this application describes data gathered before approval. None will exist: collection is off until approval.
