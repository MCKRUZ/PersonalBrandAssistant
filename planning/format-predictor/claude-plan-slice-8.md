# Format Predictor: implementation plan, slice 8 (the owner's channels against the predictions)

Revision 1, 2026-12-26. Draft for the owner's review.

This plan extends `claude-plan.md` (slices 0 to 2) and the plans for slices 3 to 7. Their rules still hold:
- official API only, no scraping;
- both flags off by default;
- every rate shows its denominator and range;
- nothing collected from other channels, and no model fitted on it, is committed to this public repository.

**Stacking.** Pull requests #65 to #70 (slices 0 to 7) and #71 (the YouTube disconnect and 30-day deletion) are open on GitHub as of 2026-12-26. The branch `format-predictor/slice-8` starts from slice 7's head (e4fcf6c). It does not contain #71; section 6 needs #71's `YouTubeDataEraser` only if it stores anything, and by default it stores nothing.

## What slice 8 delivers

The handoff's row: "My channel's results compared with the predictions. Done when each prediction is scored against what happened."

Earlier plans added two items:
- slice 5: "score each saved prediction against the owner's channel";
- slice 3 and `policy-notes.md` 5: "measure the likely-Short error rate with `creatorContentType`", which only works on channels the owner has connected.

Like slices 6 and 7, it has two parts:

| Part | What | Needs |
| --- | --- | --- |
| **A. Build** | Registering an owner channel, locked predictions, tracking it with the cohort's own code, scoring every prediction, a "Your channels" section on the results page, and the Short-guess check. Proved on fixtures. | Plan approval |
| **B. Real use** | Registering a real new channel and scoring it. No new code. | YouTube's approval, live collection, and live results for the chosen format (section 2) |

The Short-guess check (section 6) reads only the owner's connected channel, so it can run before approval. Its first live run still waits for the owner's go-ahead, as the slice 6 own-channel check did.

## 1. The finding that shapes this slice: when a prediction can exist

**No real prediction for the owner's channel can exist before YouTube approves the app.** Every odds figure comes from the cohort:
- B1's live rate for a format needs finished live channels. A channel's result is due 78 days after enrolment (slice 5), and live collection waits for approval (slice 6).
- Without `DerivedMetricsApproved`, a live channel is deleted 29 days after it is found, so nothing finishes.
- Model A's "should I start this?" table exists only if Model A ships, at slice 7's verdict: up to a year after its freeze, which needs 600 finished channels first.

**A prediction counts only if it was saved before the channel posted.** The owner can watch his own views every day, so the cohort's rule ("saved before the result is due") is too weak here. A prediction made after the first upload is refused (Q42).

**So a channel launched before live odds exist can never be scored.** If the owner starts the faceless channel now, the app has nothing honest to say about it later. The earliest scorable launch is the day the live results page first shows a rate for the chosen format, which is at least 78 days after live collection starts. Model A's odds come much later, if ever.

This is a fact about timing, not a design choice. The plan doesn't change it. The owner may launch whenever he likes; only a launch after live odds exist gets a score.

## 2. Owner decisions

All proposals, with defaults. The owner can accept them all or change any.

- **Q42. Predictions lock at registration, before the first upload.** The owner registers a channel with its format and planned length (Shorts or long). At that moment the app reads the channel once (`channels.list`) and refuses if it has any public upload. The predictions are saved in the same transaction. The alternative, allowing registration after the start and marking such predictions "made after the start", would put rows on the page that look like evidence but are not.
- **Q43. The owner channel is stored as cohort rows under its own data source.** `DataSource` gains `OwnerFixture` and `OwnerYouTubeApi`. Every cohort query already filters on the configured source (`Fixture` or `YouTubeApi`): B0, B1, slots, freezes, training, test, the funnel and the labelled view. So an owner row can't reach a cohort figure through any of them. Tracking runs a second pass over the owner source, with the same code and the same live client. The alternative, separate owner tables with their own tracking, would copy six files of tracking logic whose bugs took two review rounds to settle in slice 3, and the two copies would drift.
- **Q44. Owner predictions go in a new table, `OwnerPrediction`, not `FormatPrediction`.** *This departs from slice 7's plan, section 6, which said slice 8 would extend `FormatPrediction`.* `FormatPrediction` requires a frozen version and a feature snapshot. The live B1 that the owner will mostly see has neither. Loosening those keys would weaken the guarantees slice 7's test rests on.
- **Q45. What is predicted, and when.**
  - At registration: live B1 for the chosen format at all three levels (1,000, 10,000 and 100,000 views), from the results page's headline view.
  - At registration: if Model A is in use, its "should I start this?" cell for the chosen format and planned length, at 10,000 views, the only level the table has.
  - At day 30: if Model B is in use, its "should I keep going?" chance, from a Model B feature record written for the owner channel by slice 7's own snapshot code. It is labelled separately from the registration predictions, because it uses the channel's first views.
  - Nothing else. The frozen B1 inside a freeze isn't the odds the owner was shown, so it isn't saved.
- **Q46. A change of format is recorded, not used to drop the prediction.** The channel is scored on the format it was registered with. The owner can add a dated note ("switched to X on ..."), shown beside the score. Otherwise a format that started badly could be quietly swapped out and the record would favour the model.
- **Q47. Every prediction gets an ending, and none can be deleted or hidden.** The endings come from slice 5's `ChannelOutcomeRule`, unchanged:
  - **success** or **failure**: scored;
  - **never started** (no upload in the window) and **stopped posting**: failures, as quitters are in the cohort (Q8);
  - **missing readings**, **poorly watched** or **crossed a view-count change**: shown as "can't be scored" with the reason, and with the worst-case score (counted as a failure) beside it;
  - **channel deleted**: handled as the cohort handles a vanished channel.
  There is no delete or edit button. Retention is the only thing that removes a row.
- **Q48. What the score means is stated on the page.** Each prediction shows the chance, its range, the sample size behind it, what happened and its Brier score (the squared gap between the chance and what happened: 0 is perfect, 0.25 is what a coin flip scores). The page says one channel is one yes or no and can't show whether the model is right. An average Brier score appears from 2 scored channels, beside what B0, the overall rate, would have scored on the same channels. Calibration (do 30% predictions come true 30% of the time?) is not shown below 20 scored channels.
- **Q49. The Short-guess check computes on request and stores nothing** (section 6). It runs on the channel connected for Analytics, @matthewkruczek today, and says that one channel is a small sample that may not be like the faceless channel's videos.
- **Q50. No exception to the approval gate.** Registering and tracking an owner channel use the same gated public client and the same quota meter as the cohort. With approval off, registration of a real channel is refused with the reason.

## 3. Keeping the owner's channel out of the study, both ways

**Owner rows never reach a cohort figure.** Q43's source split does this by construction. One test covers the whole class: every planted world from slices 5 and 7 is run twice, once with owner channels added in every format with planted outcomes (some successes, some failures), and every cohort output must come out identical: results, funnel, slots, freeze, training set, predictions, verdict.

**Discovery never enrols the owner's channel.** It will be young, small and in a studied format, so date-ordered discovery could find it. `CohortChannel.ChannelId` is unique, so a second row can't be written. That is not enough on its own, because the discovery funnel would count the find as "already known" with no reason given. Discovery records it as rejected with a new reason, `OwnersChannel`, and the funnel counts it under that reason.

**A channel already in the study can't be registered.** If discovery found it first, registration is refused, and the page says the channel is part of the study.

**Fixture and real rows never mix.** `OwnerFixture` rows must carry `FIXTURE_` channel IDs; the existing database check is extended to this source. A real channel ID can only be registered under `OwnerYouTubeApi`, and an `OwnerYouTubeApi` prediction can only come from live odds.

## 4. Registration, tracking and scoring

### 4.1 Registration

`POST /api/format-predictor/owner-channels` takes a channel handle or ID, a format and a planned length. In one transaction it:
1. resolves the channel with one `channels.list` call (1 unit, through the gated, metered client);
2. refuses if the channel has a public upload, is already in the study, is already registered, or has no live odds for the format;
3. writes the owner `CohortChannel` row with `EnrolledAt` = now and the enrolment facts the cohort records (`AgeAtEnrolmentDays`, `UploadsSeenAtEnrolment` = 0, `UploadsPerWeekAtEnrolment` = 0, `ReusedAccount`);
4. writes the registration predictions (Q45), with `PredictedAt` from the database clock (`now()`).

The channel's name and ID live only in the database. Never in config, fixtures, logs or this plan; the repository is public.

### 4.2 Tracking

The owner channel is tracked from its `EnrolledAt` exactly as a cohort channel is: the 60-day window, the day-7 and day-14 readings with their tolerances, the existence sweep and the retention clocks. The only change is that `TrackingStep` and the existence sweep run once per source the pass covers, instead of once for the configured source. Its reads count against the same quota meter; one channel costs a few units a day.

### 4.3 Scoring

`OwnerScoringStep` runs after tracking in the collector pass. For each owner channel whose result is due (78 days after registration), it builds `ChannelResultFacts` with the cohort's loader and calls `ChannelOutcomeRule.Evaluate` under the outcome settings stored with the prediction. It then writes one `OwnerPredictionScore` per prediction and never changes it. A result still running at the due time waits, as the cohort's does; past the same 7 days of grace slice 7 uses, it is scored as "missing readings".

## 5. Stored rows

All are derived metrics, carry `Source`, and are append-only: the `AppendOnlyGuard` list and the Postgres `format_predictor_reject_update()` trigger both gain them. Both join `RetentionRegistry` on the derived clock and cascade with their owner channel.

- **`OwnerPrediction`**: owner channel, moment (registration or day 30), model kind (`B1Live`, `A`, `B`), model version ID (A and B only), level, format, planned length, probability, 90% range, the sample behind it (finished channels, successes, failures), the outcome-settings hash, the view-count epoch, the data cut-off of the live B1 fit, `PredictedAt` (database clock).
- **`OwnerPredictionScore`**: prediction, scored at, the ending (Q47), reached the level (yes, no or not scorable), Brier score, whether the outcome fell inside the range, the worst-case Brier score.
- **`OwnerChannelNote`**: owner channel, written at, text (Q46). The owner's own words, not YouTube data, so they are on the "own" clock (400 days).

Live B1 has no stored version, so its prediction stores the figures it showed and a hash of what produced them (settings hash, epoch, cut-off, sample counts). That is enough to say later exactly what the owner was told and why.

## 6. The Short-guess check

**What it measures.** How often "at most 180 seconds means likely Short" (slice 3) is wrong, on the owner's connected channel.

**How.** On request from the results page:
1. The YouTube Analytics API's top-videos report, with the `video` dimension required and `creatorContentType` optional, sorted by views, up to 200 videos, over the channel's whole life. **Verified** on Google's channel-reports page, 2026-12-26: "Dimensions: Required video, Optional creatorContentType".
2. `videos.list` with `contentDetails` for those videos' durations, through the owner's OAuth client (1 unit per 50 videos).
3. A table: guessed Short against YouTube's content type (`SHORTS` against `VIDEO_ON_DEMAND`; live streams and stories counted apart), with counts, the error share each way with a 90% range, and a count of videos with no Analytics row.

**What it can't tell.** A video outside the top 200 by views, or with no views, is missing from the report; the table counts those as unknown. One channel is a small sample, and @matthewkruczek's videos may not be like the faceless channel's. It covers only the channel connected for Analytics: PBA holds one active YouTube credential per purpose, so the faceless channel can't be connected alongside @matthewkruczek without replacing it.

**Stores nothing.** It answers from live calls each time, so nothing new falls under the owner's OAuth consent, and #71's eraser doesn't need to know about it. A new method on the owner's YouTube client; the existing poller doesn't change.

## 7. What the owner sees

A **Your channels** section on the results page:
- a registration form: channel, format, planned length. It shows why registration is refused when it is (no approval, no live odds for the format yet, the channel has already posted, it's in the study);
- one card per registered channel: format, registered on, the predictions as locked, and a countdown to the due date. Once scored: what happened, each Brier score, whether the outcome fell in the range, the worst case where it applies, and the owner's notes;
- the summary of Q48 once there are 2 scored channels;
- the Short-guess check, with its button and table.

Every figure is marked as ours. A clickable mockup with sample data, labelled as a mockup, goes to the owner before the frontend is built.

`GET /api/format-predictor/owner-channels`, `POST /api/format-predictor/owner-channels`, `POST /api/format-predictor/owner-channels/{id}/notes` and `GET /api/format-predictor/short-guess-check` serve it, through MediatR as slices 5 and 7 do.

## 8. Tests

Named here so the build can be held to them. Each new guard is broken once on purpose before it is trusted.

- **Locking.** A registration for a channel with any public upload is refused, and writes no row. Predictions carry the database clock. An update of any of the three tables is rejected on Postgres, and by the EF guard.
- **No leak into the study.** The planted-world run of section 3, with and without owner channels, gives identical cohort outputs.
- **Discovery.** A discovery find of a registered owner channel is rejected with `OwnersChannel` and counted under it; registering a channel already in the study is refused.
- **Sources.** An `OwnerYouTubeApi` prediction can't be written from fixture odds; an `OwnerFixture` row without a `FIXTURE_` ID is rejected by the database.
- **Every ending.** One fixture owner channel per ending in Q47 reaches it and is scored as Q47 says, including never started, stopped posting, missing readings past the grace period and crossed a view-count change.
- **Same measurement.** A fixture owner channel and a cohort channel with identical videos and readings get identical outcomes.
- **Tracking.** One owner channel failing a read doesn't stop the cohort pass, and the reverse.
- **Short-guess check.** Fixture Analytics answers covering a correct guess, each kind of wrong guess, a live stream and a video missing from the report give the expected table.
- **Retention.** The new tables are in the registry (the existing coverage test fails otherwise), and owner rows expire on their clocks.

## 9. Files

- Domain: `OwnerPrediction`, `OwnerPredictionScore`, `OwnerChannelNote`, enum values `DataSource.OwnerFixture` and `OwnerYouTubeApi`, `OwnerPredictionKind`, `OwnerPredictionMoment`, a new rejection reason `OwnersChannel`.
- Application: `Features/FormatPredictor/Owner/` with the registration command, the queries, the score rule and the live-odds reader (built from slice 5's `FormatTableBuilder`, which today keeps its rows private), and the Short-guess check query.
- Infrastructure: configurations and one migration with the trigger additions; `OwnerScoringStep`; per-source passes in `TrackingStep` and the existence sweep; the discovery rejection; the Analytics top-videos call and `videos.list` durations on the owner's client; registry entries; a deploy script `scripts/migrate-add-format-predictor-owner.sql`, generated, not applied.
- Api: four endpoints in `FormatPredictorEndpoints.cs`.
- Web: `features/format-predictor/owner/`, placed in the results page under the models section.

## 10. Risks

1. **The timing finding (section 1).** It doesn't block the build, but it decides whether the owner's first channel is ever scored.
2. **One query that skips the source filter.** Q43 relies on every cohort query filtering on source. The planted-world test in section 3 catches any that doesn't, across every output the study has; a text search wouldn't.
3. **The live-odds reader.** It must give exactly the figure the page showed. It is built by moving the row logic out of `FormatTableBuilder`, not copying it, and a test compares the two.
4. **Model B's day-30 prediction** depends on slice 7's snapshot code accepting an owner source. Checked when built; if that needs more than a source parameter, it is reported before going further.
5. **The Short-guess check's coverage.** Top 200 by views; small channels are fine, and the unknown count shows any gap.
6. **Publishing to the faceless channel from PBA is out of scope.** PBA publishes to one YouTube channel per purpose. If the faceless channel is to be published through PBA, that is a separate change to OAuth and publishing.
