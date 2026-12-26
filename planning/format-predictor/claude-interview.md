# Interview: open questions for the owner

The owner asked for questions at the end of the first session, not during it. This file holds every question only the owner can answer. Each has the default the plan currently assumes, so the plan can be read and approved before the answers arrive. A changed answer changes the sections listed under "Affects".

Status: **unanswered** (2026-12-22).

## Q1. Build slices 1–5 before YouTube answers the aggregation question?

**Answered in part (2026-12-22):** the owner agreed this clause is unlikely to block the feature, because the derived-metrics policy's own examples compare channels across owners. Approval of the use case alone is enough to switch on live collection. The remaining risk is that YouTube doesn't approve a one-person private app at all.

- **Default in the plan:** build slices 1–2 now on synthetic fixtures. They hold up whatever the answer: the tables, retention, quota guard and enrolment rules apply to any data source behind the collection interface. Decide on slices 3–5 after you submit the application.
- **Alternatives:** (a) build through slice 5 on fixtures now, accepting the work may never see live data; (b) pause all feature code until YouTube replies.
- **Affects:** slice ordering only. Not the design of slices 1–2.

## Q2. What does "under 120 days old" mean?

**Answered (2026-12-22):** age = days since the first public upload. Channels whose account predates their first upload by more than 365 days are flagged "reused account", never rejected.

`channels.list` gives the date the account was created. Many faceless channels reuse an old, empty account.

- **Default in the plan:** age = days since the channel's **first public upload**. Account creation date is stored too, and a channel whose account predates its first upload by more than 365 days is flagged as a "reused account", not rejected. This counts a reused empty account as a new channel, which matches the question "if I start a new channel today".
- **Alternative:** age = account creation date (stricter; would reject reused accounts).
- **Affects:** enrolment rules (slice 2), one stored field.

## Q3. How would a YouTube reviewer reach PBA?

Section H of the policy lets YouTube ask for access to the running app. PBA is reachable only on your private network and has no sign-in.

- **Default in the application draft:** offer a recorded walkthrough, plus temporary access on request.
- **Affects:** the application only.

## Q4. Ask for more `search.list` quota?

The default is 100 calls a day. Filling 40 formats × 50 channels could take months at that rate; the real yield is unknown until slice 6.

- **Default:** don't ask now. The application asks for no increase, which is the simpler case to approve. Ask later if slice 6 shows the yield is too low.
- **Affects:** the application and the slice 6 timeline.

## Q5. Privacy policy and terms URLs

The audit form may require them even for a one-person client. Does PBA, or matthewkruczek.ai, have pages that cover PBA?

- **Default:** none assumed. The application lists this as a checkbox for you.

## Q6. Who rates "can AI make this" and "work per video"?

The handoff wants both shown beside each format's probability, never blended into it. They are judgments about your setup.

- **Default:** the plan seeds about 40 formats with a proposed rating (a 1–5 scale for each) and marks every rating `proposed`. You confirm or change each one in slice 2, before any results are shown.
- **Affects:** the format seed data (slice 1) and the review step at the end of slice 2.

**Outcome (2026-12-22):** the owner reviewed all 45 proposed ratings and confirmed them unchanged. `scripts/confirm-format-ratings.sql` applies the confirmation in the database after the first deploy.

## Q7. If YouTube says IDs can't be kept 36 months

- **Default:** replace the IDs with a keyed hash on day 30. The key lives in the vault. Joins keep working, but a row can no longer be traced back to the channel.
- **Alternative:** keep only per-format totals after day 30 and drop per-channel rows. That loses the per-channel test in slice 7.
- **Affects:** retention job (slice 1). The design leaves room for either.

## Q8. Two of the brief's own enrolment rules select on success

**Answered (2026-12-22):** check the subscriber cap once, at first sight, and never reject a channel later for growing. Report every rate two ways: quitters counted as failures (the headline) and quitters left out (the optimistic figure), side by side.

The brief's rules are: under 25,000 subscribers, and at least 3 uploads.

- A channel that takes off in its first weeks can cross 25,000 subscribers before it's found, and gets rejected.
- A channel that quits after one or two videos never reaches 3 uploads, and drops out.

Both remove outcomes from the sample: the first removes early winners, the second removes early quitters. That's a quieter form of the "studied winners before counting losers" mistake from the brief.

- **Default in the plan:** keep both rules as written. Record enough to measure their effect: a separate reason `NeverReachedMinimumUploads`, age at enrolment, and subscriber count at first sight. Slice 5 then shows how many channels each rule removed, so the reader can judge.
- **Alternatives:** (a) count `NeverReachedMinimumUploads` channels as failures in the denominator. This is the more honest answer to "if I start a channel, what are my odds?", because quitting is a real outcome. (b) Raise or drop the subscriber cap, and judge "new" by age alone.
- **Affects:** enrolment rules (slice 2) and how slice 5 computes rates.

## Q9. What counts as a video's 14-day views when the day-14 reading is missed? (slice 3)

- **Why it matters:** readings are taken once a day, so an outage, a quota stop or a skipped run can leave no reading on exactly day 14. The rule sets the headline number.
- **Options offered:** (a) the next reading, if at most 2 days late; (b) a straight-line estimate between the readings either side; (c) an exact day-14 reading only.
- **Owner decision (2026-12-22): (a).** Use the first reading taken at least 14 days after publishing. If it is 15 to 16 days old, keep it, store its real age and mark it late. If there is no reading by 16 days, the result is missing, and missing results are counted in every report.
- **Affects:** slice 3 tracking (`DayReading`) and how slice 5 reports late and missing results.

## Q10. What does "the channel's median video" mean when we store yes/no results? (slice 3, used in slice 5)

- **Why it matters:** the headline outcome is "the channel's median video has at least 10,000 views at 14 days". Slice 3 stores, per video, whether it reached each level, not the view count. With an even number of videos the two usual medians disagree. Two videos at 2,000 and 17,000 views: the averaged median is 9,500 (fails 10,000); the upper median is 17,000 (passes).
- **Default in the plan:** a channel reaches a level when at least half of its settled videos reach it (upper median). Missing results are left out of the count and shown beside it. A video deleted before day 14 counts as not reaching the level.
- **Alternatives:** (a) "more than half" (lower median), which is stricter for channels with an even number of videos; (b) store raw 14-day view counts in the outcome row so any median can be computed later. (b) breaks the rule that only our derived result may outlive a vanished video (`policy-notes.md` 2.2), so it is not offered as a default.
- **Note (revision 5):** "deleted" here means removed from public view: the API answers the same way for a deleted video and one made private. A result counts as deleted before day 14 only when the video was confirmed gone and its first missed reading was at or before day 14; otherwise it stays missing.
- **Affects:** what the outcome row stores (slice 3) and the channel-level rate in slice 5.
- **Status:** open, waiting on the owner.

## Q11. Should the day-7 result use the same 2-day tolerance as day 14? (slice 3)

- **Why it matters:** model B (slice 7) learns from a video's first week. Q9 set a 2-day tolerance for the day-14 result only.
- **Default in the plan:** yes, the same rule shifted: on time from 7 to 8 days, late from 8 to 9, missing past 9. Real ages are stored, so late readings can be filtered out later.
- **Alternative:** a 1-day tolerance at day 7 (missing past 8). Cleaner early numbers, more missing results after any outage.
- **Status:** open, waiting on the owner.

## Q16. Which format does a channel count under in the results? (slice 5)

- **Why it matters:** each channel has two formats: the search that first found it (its sampling stratum) and the one the labeller assigns from its videos (Q14). Quitters have no labelled videos, so a rate grouped by labelled format can't count them, which conflicts with Q8.
- **Options offered:** (a) search format as the headline, labelled format shown beside it with how often they agree; (b) labelled format, with quitters in a separate "format unknown" group; (c) both, with no headline.
- **Owner decision (2026-12-23): (a).** The tradeoff accepted: if searches pull in channels making other formats, real differences between formats look smaller than they are. The agreement figure measures this once labels are real.
- **Affects:** every slice 5 rate, and B1 as the model slice 7 must beat.

## Q21. Young channels waiting when a format's 50 slots fill (slice 5, changes slice 2)

- **Why it matters:** the enrolment rules check "format full" before age and minimum uploads, so a deferred channel in a full format is rejected before anyone learns whether it quit. Formats that fill fast lose their quitters and look better.
- **Options offered:** (a) keep following them weekly, only to learn whether they reach 3 videos or quit, never tracked or labelled, about 1-2 quota units per channel per week; (b) count quitters only until a format fills and warn that fast-filling formats undercount quitting.
- **Owner decision (2026-12-23): (a).**
- **Affects:** slice 2's enrolment rules (capacity checked last) and slice 5's two-part rate.
- **Superseded by Q23 (2026-12-23).** No channel waits any more, so this question no longer arises.

## Q23. When does a channel take one of its format's 50 slots? (slice 5, changes slice 2)

- **Why it matters:** with slots given only after a channel posts 3 videos, each slot goes to whichever channel posts fastest. Posting is tied to success, so the sample leans toward channels likely to succeed, and the review found leak after leak in fixing it afterwards (round 2, I1 and I2).
- **Options offered:** (a) slot at first sight: a young, small channel takes its slot when found, in found order, and posting becomes something we observe; quitters are ordinary failures; (b) keep the 3-upload rule and patch the estimate (Q21's design).
- **Owner decision (2026-12-23): (a).** The tradeoff accepted: each format's 50 slots now include its quitters, so fewer channels that kept posting are watched, and "if I keep posting" ranges are wider. This changes the handoff's literal enrolment rule.
- **Affects:** slice 2's enrolment (the minimum-uploads rule, deferral and re-checks are removed), and every slice 5 rate. Replaces Q21.

## Q24. Under Q23, how is a quitter with 1 or 2 videos judged? (slice 5, reading of Q8)

- **Why it matters:** Q8 said "quitters counted as failures". Under Q23 a quitter may still have 1 or 2 window videos with real views. Read literally, a channel whose 2 videos both pass 10,000 views is a failure.
- **Options offered:** (a) judge it by its videos, like every other channel; (b) always a failure.
- **Owner decision (2026-12-23): left to Claude. Claude chose (a).** The handoff's outcome is the channel's median video, and (b) would make the headline partly a measure of posting. A quitter that posts nothing is still a failure. Every rate carries `QuitterSuccesses`, so the literal reading can be read off the page (Successes minus QuitterSuccesses).
- **Affects:** slice 5's outcome rule (section 3) and every `RateDto`.
