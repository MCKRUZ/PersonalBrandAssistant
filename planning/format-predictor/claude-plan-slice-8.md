# Format Predictor: implementation plan, slice 8 (the owner's channels against the predictions)

Revision 3, 2026-12-26. Draft for the owner's review. Revisions 2 and 3 fold in review rounds 1 and 2; section 11 lists each finding and what changed. Revision 3's fixes have not been reviewed.

This plan extends `claude-plan.md` (slices 0 to 2) and the plans for slices 3 to 7. Their rules still hold:
- official API only, no scraping;
- both flags off by default;
- every rate shows its denominator and range;
- nothing collected from other channels, and no model fitted on it, is committed to this public repository.

**Stacking.** Pull requests #65 to #70 (slices 0 to 7) and #71 (the YouTube disconnect and 30-day deletion) are open on GitHub as of 2026-12-26. The branch `format-predictor/slice-8` starts from slice 7's head (e4fcf6c). It does not contain #71. Slice 8 doesn't need #71: the one piece that touches the owner's OAuth data (section 6) stores nothing.

## What slice 8 delivers

The handoff's row: "My channel's results compared with the predictions. Done when each prediction is scored against what happened."

Earlier plans added two items:
- slice 5: "score each saved prediction against the owner's channel";
- slice 3 and `policy-notes.md` 5: "measure the likely-Short error rate with `creatorContentType`", which works only on channels the owner has connected.

Like slices 6 and 7, it has two parts:

| Part | What | Needs |
| --- | --- | --- |
| **A. Build** | Registering an owner channel, locked predictions, tracking it with the cohort's own code, scoring every prediction, a "Your channels" section on the results page, and the Short-guess check. Proved on fixtures. | Plan approval |
| **B. Real use** | Registering a real new channel and scoring it. No new code. | YouTube's approval, live collection, and live results for the chosen format (section 1) |

The Short-guess check (section 6) reads only the owner's connected channel, so it can run before approval. Its first live run still waits for the owner's go-ahead, as the slice 6 own-channel check did.

## 1. The finding that shapes this slice: when a prediction can exist

**No real prediction for the owner's channel can exist before YouTube approves the app.** Every odds figure comes from the cohort:
- B1's live rate for a format needs finished live channels. A channel's result is due 78 days after enrolment (slice 5), and live collection waits for approval (slice 6).
- Model A's "should I start this?" table exists only if Model A ships, at slice 7's verdict: up to a year after its freeze, which needs 600 finished channels first.

**A prediction counts only if it was saved before the channel posted.** The owner can watch his own views every day, so the cohort's rule ("saved before the result is due") is too weak here. A prediction made after the first upload is refused (Q42).

**So a channel launched before live odds exist can never be scored.** If the owner starts the faceless channel now, the app has nothing honest to say about it later. The earliest scorable launch is the day the live results page first shows a finished channel in the chosen format, which is at least 78 days after live collection starts. Model A's odds come much later, if ever.

This is a fact about timing, not a design choice. The owner may launch whenever he likes; only a launch after live odds exist gets a score.

## 2. Owner decisions

All proposals, with defaults. The owner can accept them all or change any.

- **Q42. Predictions lock at registration, before the first upload.** The owner registers a channel by its channel ID (shown in YouTube Studio), with its format and planned length (Shorts or long). The app reads the channel once (`channels.list`, 1 unit) and refuses if it has any public upload. Then, in one transaction, it saves the channel and its predictions. The alternative, allowing registration after the start and marking such predictions "made after the start", would put rows on the page that look like evidence but are not.
- **Q43. The owner channel is stored as cohort rows under its own data source.** `DataSource` gains `OwnerFixture` and `OwnerYouTubeApi`. The review checked every cohort read: the results loader, the funnel, slot counts, freezes, training and test selection, labelling, the existence sweep and the status pages all filter on the configured source. The two that don't, the retention sweeper and discovery's known-channel check, skip it on purpose. So an owner row can't reach a cohort figure through any of them. Tracking runs a second pass for the owner source, with the same code and the same live client (4.2). The alternative, separate owner tables with their own tracking, would copy six files of tracking logic whose bugs took two review rounds to settle in slice 3, and the two copies would drift.
- **Q44. Owner predictions go in a new table, `OwnerPrediction`, not `FormatPrediction`.** *This departs from slice 7's plan, section 6, which said slice 8 would extend `FormatPrediction`.* `FormatPrediction` requires a frozen version and a feature snapshot. The live B1 that the owner will mostly see has neither. Loosening those keys would weaken the guarantees slice 7's test rests on.
- **Q45. What is predicted at registration.**
  - B1 for the chosen format at each level (1,000, 10,000 and 100,000 views), in the **current** view-count epoch, the one the new channel will be measured in. The page's default epoch can be an older one with more finished channels, so registration doesn't simply copy the page.
  - B0, the overall rate, at each level in the same epoch, so the summary (Q48) can compare against it without using later data.
  - If Model A is in use: its "should I start this?" cell for the chosen format and planned length, at 10,000 views, the only level the table has.
  - Registration is refused for a format with no finished channel in the current epoch at a level, where "finished" means counted in the headline rate (`RateCounting.InRate`). B1 would still give it a rate, borrowed entirely from the other formats, and that isn't a prediction about this format.
- **Q46. No Model B "should I keep going?" prediction for owner channels.** Model B learned from cohort channels, which are found through a video, so every one had at least one upload when it enrolled, and its pace and uploads-at-enrolment features describe that. An owner channel registers with none, so Model B would be scoring a channel unlike any it trained on. It would also need the LLM to label the owner's videos and slice 7's freeze rules applied to a second source. The alternative is to build it with those changes and mark every such prediction as outside the model's training data.
- **Q47. A change of format is recorded, not used to drop the prediction.** The channel is scored on the format it was registered with. The owner can add a dated note ("switched to X on ..."), shown beside the score. Otherwise a format that started badly could be quietly swapped out and the record would favour the model.
- **Q48. Every prediction gets an ending, and none can be deleted or hidden.** The endings are the ones slice 5's `ChannelOutcomeRule` gives a cohort channel, with the same rule and settings:
  - **success**: at least half of the settled day-14 videos in the window reached the level;
  - **failure**: fewer than half did, or the channel posted nothing in the window ("never started");
  - **stopped posting** is not an ending of its own. As in the cohort's headline rate (slice 5, Q8), a channel that stops is judged by the videos it posted; the page shows that it stopped;
  - **can't be scored**: missing readings, poorly watched, or crossed a view-count change, shown with the reason. Beside it, a worst case that counts it as a failure. *This is broader than the cohort's worst case, which counts only missing results as failures*; the page says so;
  - **channel deleted**: handled as the cohort handles a vanished channel.
  There is no delete or edit button. Retention is the only thing that removes a row.
- **Q49. What the score means is stated on the page.** Each prediction shows the chance, its range, the sample behind it, what happened and its Brier score (the squared gap between the chance and what happened: 0 is perfect, 0.25 is what a coin flip scores). The page says one channel is one yes or no and can't show whether the model is right. An average Brier score appears from 2 scored channels, beside the score B0 would have got on the same channels. Calibration (do 30% predictions come true 30% of the time?) is not shown below 20 scored channels.
- **Q50. The owner's window starts at registration.** The cohort's 60 days start when a channel enrols, after its first upload. An owner channel enrols at registration, before any upload, so its first video is inside the window and any delay before it shortens the window. A channel that posts nothing in 60 days is a failure. The page says this at registration: "Your 60 days start now." The alternative, starting the window at the first upload, would let a channel wait out a bad start without ever being scored.
- **Q51. The Short-guess check computes on request and stores nothing** (section 6). It runs on the channel connected for Analytics, @matthewkruczek today, and says that one channel is a small sample that may not be like the faceless channel's videos.
- **Q52. No exception to the approval gate.** Registering and tracking a real owner channel use the same gated client and the same quota as the cohort. With approval off, registration of a real channel is refused with the reason.

## 3. Keeping the owner's channel out of the study, both ways

**Owner rows never reach a cohort figure.** Two tests cover the class:
- **Every output.** Every planted world from slices 5 and 7 runs twice, once with owner channels added in every format with planted outcomes (some successes, some failures). Every cohort output must come out identical: results, funnel, slots, freeze, training set, predictions, verdict.
- **Every write.** The planted worlds seed rows directly, so they can't catch the likeliest leak: an owner video written under the cohort source by the tracking pass. A collector-level test runs the real passes on fixtures with both sources and checks the `Source` of every row written. Rows take their source from three places today: videos from their channel (`TrackingStep.Uploads.cs:227`), tracking rows from the channel (`ChannelVanishRule.cs:55`), outcome rows from the video (`VideoSettler.cs:71`); the rest from the pass. All are covered. One cohort-source row about the owner's channel is expected: if discovery's search finds it, the search hit is recorded under the cohort source (`DiscoveryStep.cs:137-140`). No figure reads hits, so the test expects that row and nothing else.

**One meaning of "fixture".** The review found seven checks that compare a source with `DataSource.Fixture` (in `AcceptedVersions`, `ModellingRunner`, `LabellingStep`, `CreateLabelCheckSample`, `GetFormatPredictorResults`, `GetFormatPredictorModels`); a build-time search confirms there are no others. Each would treat `OwnerFixture` as live. They move to one `IsFixture()` helper, and a test passes every source value through each.

**Discovery never enrols the owner's channel.** It will be young, small and in a studied format, so date-ordered discovery could find it. Today discovery skips a channel ID it already holds (`DiscoveryStep.cs:156-167`), and `CohortChannel.ChannelId` is unique, so no cohort row can be written for it. That is kept as it is: the skip is silent, and no cohort figure counts it. A test registers an owner channel, plants it in discovery's results, and checks no cohort row appears. *Revision 1 proposed a new rejection reason counted in the funnel. The funnel counts only cohort rows, so that would need a second row for the channel, which the unique index forbids, and it would change a cohort figure.*

**A channel already in the study can't be registered.** If discovery found it first, registration is refused, and the page says the channel is part of the study.

**Fixture and real rows never mix.** The three database checks that require `FIXTURE_` IDs for fixture rows (on channels, videos and discovery hits) are extended from source 1 to both fixture sources. A real channel ID can only be registered under `OwnerYouTubeApi`, and an `OwnerYouTubeApi` prediction can only come from live odds.

## 4. Registration, tracking and scoring

### 4.1 Registration

`POST /api/format-predictor/owner-channels` takes a channel ID, a format and a planned length.
1. Before any transaction, it reads the channel with one `channels.list` call through the gated, metered client.
2. It refuses if the channel has a public upload, is already in the study, is already registered, or has no finished channel in the format (Q45).
3. In one transaction, it writes:
   - the owner `CohortChannel` row: status Enrolled, `FirstFoundAt` and `EnrolledAt` = now, `LastConfirmedAt` = now, `StratumFormatId` = the chosen format, `AgeAtEnrolmentDays`, `UploadsSeenAtEnrolment` = 0, `UploadsPerWeekAtEnrolment` = 0. `ReusedAccount` stays unset: it needs a first upload to compare against (`EnrolmentRules.cs:69`);
   - its metadata row, as enrolment writes one (`EnrolmentEvaluator.cs:151-161`): the uploads playlist ID, `AccountCreatedAt`, `RefreshedAt` = now and `Source`. Without the playlist ID every uploads check is skipped and the channel would end as poorly watched; `RefreshedAt` is the row's retention clock, so left unset the next retention run would delete it;
   - the registration predictions (Q45), with `PredictedAt` from the database clock (`now()`).

It writes no `CohortChannelSnapshot` and no `EnrolmentDecision`, on purpose: no outcome reads them for an enrolled channel (`ResultsLoader` reads decisions only for rejected channels), and an owner channel was never a discovery candidate.

The channel's name and ID live only in the database. Never in config, fixtures, logs or this plan; the repository is public.

### 4.2 Tracking

The owner channel is tracked from its `EnrolledAt` exactly as a cohort channel is: the 60-day window, the day-7 and day-14 readings with their tolerances, the existence sweep and the retention clocks.

**The one change: the row source is passed to the pass, not taken from the client.** `TrackingStep` and the existence sweep take their source from the client today (`TrackingStep.cs:37`, `ExistenceSweepStep.cs:39`). They gain a row-source parameter. The client stays one client, so its own source stays `YouTubeApi` (or `Fixture`): the quota guard budgets per client source (`QuotaGuard.cs:46`), and an owner-sourced client would get a second full daily quota. The pairing is fixed: `Fixture` with `OwnerFixture`, `YouTubeApi` with `OwnerYouTubeApi`.

**Owner work runs as its own steps.** The collector's day records keep one ending per step name (`CollectorPassStore.cs:28-30`, `CollectorDayState`), and the live-week page groups by name and measures the cohort's per-channel cost from ledger rows marked `Tracking` (`LiveWeekStatusReader.cs:98-104, 157`). A second run under the same names would hide one ending behind the other and mix the two costs. So the owner work gets three step names, `OwnerTracking`, `OwnerExistenceSweep` and `OwnerScoring`, with its own ledger rows. They are registered before discovery (`DependencyInjection.FormatPredictor.cs:59-65`), because discovery spends the shared quota first and a cohort day that runs out would otherwise leave the owner unread; they cost a few units. Their endings are shown on the live-week page beside the cohort's and don't count in the cohort's day verdict (`LiveDayVerdict`), which stays about the study.

**An empty uploads playlist.** Every owner channel starts with no uploads; no cohort channel ever does. In today's code, a "not found" answer for the playlist marks the channel and the channel check that follows decides the day (`TrackingStep.Uploads.cs:102-144`), and an empty list counts as a checked day. **Unverified:** which of the two live YouTube gives for an empty uploads playlist. A test runs an owner channel through both answers and requires both to end as a checked day, so "never started" is never mistaken for poorly watched. The first real owner channel confirms the live answer in Part B.

**Health.** The tracking status page shows the owner steps' last run and failures beside the cohort's.

### 4.3 Scoring

`OwnerScoringStep` runs after tracking in the collector pass. For each owner channel whose result is due (78 days after registration), it loads `ChannelResultFacts` with the cohort's loader, which already takes a source (`ResultsLoader`), and calls `ChannelOutcomeRule.Evaluate` with the outcome settings stored in the prediction, except the view-count change dates, which are read live, as slice 7's `FreezeStore` does (`FreezeStore.cs:21-35`): a change YouTube announces after registration must still be able to split the window. The score row records the dates it used. It writes one `OwnerPredictionScore` per prediction and never changes it. A result still running at the due time waits, as the cohort's does; after the same 7 days of grace slice 7 uses, it is scored as "can't be scored: missing readings".

## 5. Stored rows

All are derived metrics, carry `Source`, and are append-only: the `AppendOnlyGuard` list and the Postgres `format_predictor_reject_update()` trigger both gain them. All join `RetentionRegistry` and cascade with their owner channel.

- **`OwnerPrediction`** (derived clock): owner channel, model kind (`B0`, `B1Live`, `A`), model version ID (A only), level, format, planned length, probability, 90% range, the sample behind it (finished channels, successes, failures), the view-count epoch, `PredictedAt` (database clock), and what produced it:
  - the outcome settings as JSON plus a hash, as slice 7's freeze row stores them, so scoring uses exactly those settings;
  - for B1: every format's counts at that moment, the estimator's draws and seed, and the data cut-off, so the figure can be recomputed exactly. B0 is a Jeffreys range with no draws (`RateCounting.cs:47-51`), so its counts are enough.
- **`OwnerPredictionScore`** (derived clock): prediction, scored at, the ending (Q48), reached the level (yes, no or can't be scored), Brier score, whether the outcome fell inside the range, the worst-case Brier score, and the view-count change dates used.
- **`OwnerChannelNote`**: owner channel, written at, text (Q47). The owner's own words, not YouTube data. It goes only with its channel: on the 400-day own clock it would vanish while the score it explains is still shown.

## 6. The Short-guess check

**What it measures.** How often "at most 180 seconds means likely Short" (slice 3) is wrong, on the owner's connected channel.

**How.** On request from the results page:
1. The YouTube Analytics API's top-videos report, with the `video` dimension required and `creatorContentType` optional, sorted by views, up to 200 videos, over the channel's whole life. **Verified** on Google's channel-reports page, 2026-12-26: "Dimensions: Required video, Optional creatorContentType".
2. `videos.list` with `contentDetails` for those videos' durations, through the owner's OAuth client (1 unit per 50 videos).
3. A table: guessed Short against YouTube's content type (`SHORTS` against `VIDEO_ON_DEMAND`; live streams and stories counted apart), with counts, the error share each way with a 90% range, and a count of videos with no Analytics row.

**What it can't tell.** A video outside the top 200 by views, or with no views, is missing from the report; the table counts those as unknown. One channel is a small sample, and @matthewkruczek's videos may not be like the faceless channel's. It covers only the channel connected for Analytics: PBA holds one active YouTube credential per purpose, so the faceless channel can't be connected alongside @matthewkruczek without replacing it.

**Stores nothing.** It answers from live calls each time, so nothing new falls under the owner's OAuth consent, and #71's eraser doesn't need to know about it. It is a new method on the owner's YouTube client; the existing poller doesn't change.

## 7. What the owner sees

A **Your channels** section on the results page:
- a registration form: channel ID, format, planned length, and "Your 60 days start now" (Q50). It shows why registration is refused when it is: no approval, no finished channel in the format yet, the channel has already posted, or it's in the study;
- one card per registered channel: format, registered on, the predictions as locked, the day count and due date, and the owner pass's last read. Once scored: what happened, each Brier score, whether the outcome fell in the range, the worst case where it applies, and the owner's notes;
- the summary of Q49 once there are 2 scored channels;
- the Short-guess check, with its button and table.

Every figure is marked as ours. A clickable mockup with sample data, labelled as a mockup, goes to the owner before the frontend is built.

`GET /api/format-predictor/owner-channels`, `POST /api/format-predictor/owner-channels`, `POST /api/format-predictor/owner-channels/{id}/notes` and `GET /api/format-predictor/short-guess-check` serve it, through MediatR as slices 5 and 7 do.

## 8. Tests

Named here so the build can be held to them. Each new guard is broken once on purpose before it is trusted.

- **Locking.** A registration for a channel with any public upload is refused and writes no row. Predictions carry the database clock. An update of any of the three tables is rejected on Postgres, and by the EF guard.
- **No leak.** The every-output and every-write tests of section 3.
- **Fixture checks.** Every source value through each `IsFixture()` call site.
- **Discovery.** A registered owner channel planted in discovery's results produces no cohort row and changes no cohort figure; registering a channel already in the study is refused.
- **Sources.** An `OwnerYouTubeApi` prediction can't be written from fixture odds; an `OwnerFixture` row without a `FIXTURE_` ID is rejected by the database.
- **Registration rows.** A registered fixture channel with no uploads, tracked for 78 days with one planted video, gets checked days and a scored ending, not poorly watched.
- **Empty playlist.** Both "not found" and an empty list for an owner channel's playlist end as a checked day. The fixture client answers a channel with no uploads with an empty list (`FixturePublicChannelDataSource.cs:75-87`), so the "not found" case needs a new `FixtureSourceBehaviour` switch. Owner fixture channels are planted in the `SyntheticWorld`, or the channel check would find them missing.
- **Long runs.** Tests that run 78 days or more run with approval on, or with retention off, since without approval derived rows last 29 days.
- **Every ending.** One fixture owner channel per ending in Q48 reaches it and is scored as Q48 says: success, failure, never started, stopped after one good video (a success, flagged as stopped), missing readings past the grace period, poorly watched, crossed a view-count change, deleted.
- **Same rule.** An owner channel and a cohort channel with identical window videos and readings get identical outcomes.
- **Reproducible odds.** A stored B1 or B0 prediction recomputed from its stored counts, draws and seed gives the same figure; the registration B1 equals the results page's row for the same epoch and level (`FormatTableBuilder.Build`, whose rows are already public).
- **Independence.** One owner channel failing a read doesn't stop the cohort pass, and the reverse. Owner steps keep their own day records and ledger rows, and the cohort's day verdict and per-channel cost come out the same with and without owner channels.
- **Short-guess check.** Fixture Analytics answers covering a correct guess, each kind of wrong guess, a live stream and a video missing from the report give the expected table.
- **Retention.** The new tables are in the registry (the existing coverage test fails otherwise), and owner rows expire on their clocks.

## 9. Files

- Domain: `OwnerPrediction`, `OwnerPredictionScore`, `OwnerChannelNote`; `DataSource.OwnerFixture` and `OwnerYouTubeApi` with `IsFixture()` and the owner pairing; `OwnerPredictionKind`, `OwnerEnding`.
- Application: `Features/FormatPredictor/Owner/` with the registration command, the queries, the score rule and the odds reader (calling `FormatTableBuilder.Build` for the current epoch), and the Short-guess check query.
- Infrastructure: configurations and one migration with the trigger and check-constraint changes; `OwnerScoringStep`; the row-source parameter in `TrackingStep` and the existence sweep; the three owner step names in `CollectorStepNames` and their registration before discovery; the Analytics top-videos call and `videos.list` durations on the owner's client; registry entries; a deploy script `scripts/migrate-add-format-predictor-owner.sql`, generated, not applied.
- Api: four endpoints in `FormatPredictorEndpoints.cs`.
- Web: `features/format-predictor/owner/`, placed in the results page under the models section.

## 10. Risks

1. **The timing finding (section 1).** It doesn't block the build, but it decides whether the owner's first channel is ever scored.
2. **A query that skips the source filter.** Q43 relies on every cohort read filtering on source. The review checked them; the two tests in section 3 catch any that a later change breaks, across every output and every write.
3. **The empty-playlist answer** is unverified live (4.2). Both answers are handled and tested; the first real channel confirms which one YouTube gives.
4. **The window starts before the first video** (Q50). It measures the owner's launch speed as well as the format. The page says so; the alternative has a worse flaw.
5. **The Short-guess check's coverage.** Top 200 by views; small channels are fine, and the unknown count shows any gap.
6. **Publishing to the faceless channel from PBA is out of scope.** PBA publishes to one YouTube channel per purpose. If the faceless channel is to be published through PBA, that is a separate change to OAuth and publishing.

## 11. Review round 1: findings and changes

| # | Finding | Change |
| --- | --- | --- |
| 1 | The endings misread slice 5's Q8: a channel that stops posting is judged by its videos, not failed. | Q48 lists the rule's real endings; "stopped" is a flag. Test updated. |
| 2 | Scoring "with the stored settings" but only a hash was stored. | Settings JSON plus hash (section 5). |
| 3 | A counted `OwnersChannel` rejection can't be built: the funnel counts only cohort rows and the unique index forbids a second row. | Silent skip kept and tested (section 3). |
| 4 | Registration wrote too little: no metadata row, so no uploads check would count; missing status and dates. | Full row list in 4.1. |
| 5 | An empty uploads playlist was never seen in the cohort. | Both answers handled and tested; live answer unverified (4.2). |
| 6 | Model B for owner channels needed labels, the freeze's rules and features outside its training data. | Left out (Q46), with the reason. |
| 7 | One source was used for both the client and the rows; an owner-sourced client would get a second quota. | Row source passed to the pass; fixed pairing; owner pass first (4.2). |
| 8 | Seven `== Fixture` checks would treat `OwnerFixture` as live. | One `IsFixture()` helper, tested (section 3). |
| 9 | The leak test seeded rows directly, missing a tracking-pass leak. | Every-write collector test added (section 3). |
| 10 | The window starts at registration, unlike the cohort's. | Q50 states it, with the reason and the page text. |
| Nits | IDs only; a format with no finished channel; current epoch; `Rows` already public; B0 stored; broader worst case; reproducibility inputs; all three check constraints; the call before the transaction; owner health visible. | All applied. |

**Review round 2** (of revision 2's changes only):

| # | Finding | Change |
| --- | --- | --- |
| 1 | A second run under the same step names collides in the day records and mixes quota costs; "owner first" didn't hold, since discovery runs first. | Three owner step names, registered before discovery, kept out of the cohort's day verdict (4.2). |
| 2 | Scoring with stored settings froze the view-count change dates, so "crossed a change" could never happen. | Change dates read live, as `FreezeStore` does, and recorded (4.3, section 5). |
| 3 | The metadata row lacked `RefreshedAt` (its retention clock) and `Source`. | All fields listed; no snapshot or decision row, on purpose (4.1). |
| Nits | Empty-playlist claim holds (test notes added); three source origins and the expected discovery hit; B0 has no draws; "finished" defined per level; notes go with their channel; long tests run approved. | All applied. |

## 12. As built: where the code differs from this plan

- **No "fell inside the range" field (sections 5 and 7, Q49).** A single channel's outcome is 0 or 1, and the range is around a rate, so the outcome is almost never inside it. The field would read as a miss nearly every time and tell the owner nothing. Each score keeps the ending, whether the level was reached, the Brier score and the worst-case Brier score.
- **The Short-guess check lives in `Features/ChannelAnalytics` (section 6, section 9).** It reads the owner's own analytics with the OAuth client, and `FormatPredictorArchitectureTests` bans that client from the Format Predictor namespaces. Keeping the ban intact was worth more than the folder name. Endpoint: `/short-guess-check` in the Format Predictor group.
- **Owner step health (4.2).** The owner steps show in the live-week step list and in the "Your channels" response (`Steps`), not on the tracking status page.
- **A guard test changed on purpose.** `CollectorDependencyTests` now lists the two owner tracking steps and the registration handler as takers of the channel data source (4.1: one gated, metered read in the owner's own request), and counts nine steps.
- **Logging (4.1, "only in the database").** The owner's rows go through the study's tracking, sweep, vanish and video-writer code, whose log lines named YouTube channel and video IDs. Those lines now name internal row IDs; the per-video save-failure lines say "an owner row" on owner runs. A test captures every log line of an owner pass through each warning path and fails on any owner ID.
- **Registration refusals.** On real data with the approval gate closed, registration says "not approved" before any work (it said "no finished channel" before). A refused save is reported as "in the study" or "already registered" only when the ID really is held; anything else is rethrown.
- **Owner scoring clears its staged rows** when it ends, so a failed save can't ride along on discovery's save in the same pass.
- **Every output (section 3).** Covered twice: the modelling-runner world (results, models page, status, every stored study row) and the collector's planted world (results at each level, models page, study row counts per table; owner reads add quota-ledger rows under the shared source, as expected). Slice 7's planted model worlds are in memory with no database rows to add owners to, so they are not twinned.
- **The Model A planned-length test swaps in a stored model.** The planted world gives Shorts and long videos the same figure, so the test replaces the fitted version (same id) with one whose Shorts figure is half the long one, and registers once with each planned length. Using the long figure for both now fails it.
- **Each card lists the day each video went out** (`VideoDays`, days since registration), which the mockup's cards need. It uses YouTube's publish time once read, the first sighting before that.

- **The Short-guess check keeps a good answer for 10 minutes** (security review): each check spends up to about 45 units of the owner's Google quota and nothing else limits the endpoint, so a reload or a polling tab now gets the kept answer, one check runs at a time, and a failure is never kept. The answer is kept with the channel's uploads list, and the channel lookup (1 unit) runs each time, so a reconnected channel is checked afresh. Every failure YouTube causes, including a token-read error or an HTTP timeout, returns the fixed message; a missing or revoked connection keeps the token store's own fixed wording ("not connected", "reconnect required"), because it tells the owner what to do. The Analytics report is asked before the uploads list, so a report without the content-type column costs no uploads pages.
- **Registration relies on the owner's word** (security review, policy). It checks that the channel exists, has never posted and isn't in the study; it does not prove the channel belongs to the owner. Any public channel with no uploads could be registered and would then be tracked under the owner source. Proving ownership would need the channel connected over OAuth, which a separate faceless channel may not be. Open for the owner.
- **Database error detail in logs.** Log lines that pass a save exception rely on Npgsql leaving key values out of its messages, which is its default. No tracked config sets `Include Error Detail`; the host's own settings weren't checked.
- **The screen is layout A** (the owner's pick from the mockup): the form on the left, the table on the right. It goes to one column when the section itself is narrower than 960 px (the app's sidebar takes part of the screen, so the screen width is the wrong test), and each table row becomes a labelled card below 560 px. Rows lead with the channel ID, since an owner's channels usually share a format. An ending shared by every level is said once, and a channel that never posted is not also called "stopped posting". Each locked figure in the drawer shows its own level's sample ("19 of 46 reached it"), because each level is judged on its own finished channels.
- **The window length is read, never typed.** Each card's "Day N of W" uses the window locked into its predictions (`ObservationDays` on the card), and the form's sentence uses today's window (`RegisterNote`, built from settings). Both said 60 whatever the setting before the browser check caught it.
- **A deleted channel** reads "Channel deleted, waiting for its result" until it is scored, and the section says every figure in it is ours except the Short-guess check's YouTube labels.
- **Retention and local checks.** While unapproved, retention deletes study rows older than 30 days, fixture rows included, and it runs even with the predictor switched off, so synthetic owner channels older than that disappear from a local database. Real registration needs approval, which brings the 36-month limit, so this matters only for local checks.
