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
