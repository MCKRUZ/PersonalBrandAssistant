# Format Predictor: synthesized spec (slices 0–2)

Sources: the owner's handoff (`spec.md`), the policy and quota reading (`policy-notes.md`), the codebase research (`claude-research.md`), and the open questions with their defaults (`claude-interview.md`). Where these disagree, this file records the decision and why.

## Goal of the whole feature

Estimate, for each of about 40 YouTube content formats, the chance that a brand-new small channel's median video reaches 1,000, 10,000 or 100,000 views by day 14. Then test those estimates on channels held out from the estimation. Every number carries its sample size, its failures and a range. Shorts and long videos are reported separately. "Can AI make this" and "work per video" sit beside each probability and are never folded into it. If no format is a good bet, the feature says so.

## Scope of this plan

Only slices 0, 1 and 2. Slices 3–8 are described just enough to keep the slice 1–2 design from blocking them.

- **Slice 0 (this session):** plan, policy notes, audit application draft, removal of the exposed key from `CLAUDE.md`.
- **Slice 1:** tables, configuration and gates, the public-data client interface and a fixture implementation, the quota ledger and guard, and the retention job. Done when tests prove expired data is deleted and the quota stop works.
- **Slice 2:** discovery and enrolment, on fixtures only. Done when tests prove view counts cannot affect who is enrolled, and every rejection is recorded with a reason.

## Hard constraints

1. **Two gates, both default off.** `FormatPredictor:Enabled` and `FormatPredictor:DerivedMetricsApproved`. The second means YouTube has approved PBA's "Analytics & Reporting" use case for derived metrics and extended storage. The cross-owner question is asked in the application, but its answer isn't a precondition (owner decision, 2026-12-22). Setting it also requires an `ApprovalReference`. While it is false, no code path may call YouTube for another channel's data. This is enforced by the service composition (every live source is wrapped by the approval gate, and no unwrapped live source is registered) and proved by tests, not by a scattered `if`.
2. **Retention enforced in code.** Text (titles and the like): 30 days, always. Metadata: kept only while it's re-read within 30 days. Statistics: 30 days while unapproved; once approved, up to 36 months while the item is re-confirmed to exist every 30 days. Derived data: 30 days while unapproved, up to 36 months once approved. Each limit is applied minus a safety margin. All limits come from validated config. Retention runs even when the feature is off, and collection refuses to run while retention is unhealthy.
3. **No other channels in `ChannelMetricSnapshot`.** New tables only.
4. **Official API only.** No page fetching, no yt-dlp, no third-party scrapers, now or in fixtures.
5. **One Google project.** The public-lookup API key comes from the same project, kept in user secrets or the vault, never in the repo.
6. **Quota safety.** The predictor's spend is metered per bucket against a configured ceiling. Google's `quotaExceeded` stops collection until the next Pacific-time day, whatever the ledger says.
7. **Sampling integrity.** Enrolment rules never read view counts. Discovery uses date order only; relevance-ordered discovery isn't built in slices 1–2. Every rejection is stored with a result for every rule. Channels that stop or vanish stay as outcomes, kept as our derived record once their raw data must go.
8. **Public repo.** No keys, no collected data, no models built from collected data in git. Fixtures are synthetic and obviously fake.
9. **Don't touch publishing, OAuth or existing analytics.** The stale quota comments in the upload pacer are reported, not fixed.

## Decisions made in planning

| Topic | Decision | Why |
| --- | --- | --- |
| Base branch | Each slice branches from `v2-rebuild` (or from the previous slice's merged branch) | Owner's instruction; verified `v2-rebuild` is newer |
| Daily stats call | `videos.batchGetStats` in its own bucket, not `videos.list` | New in 2026: returns publish time and duration, and keeps tracking off the shared bucket |
| Quota ledger vs the pacer's "no ledger" rule | The ledger counts only the predictor's own calls, against its own ceiling | The pacer derives spend from bookings. The predictor has no bookings, only many small calls, so it must meter them. It never claims to know the whole project's spend. |
| Channel age | Days since first public upload. Account age stored; reused accounts flagged | Default for Q2 |
| Short detection | Duration ≤ 180 s, labelled "likely Short" | No API flag exists; error rate measurable only on owned channels |
| View-count epochs | Config list (2025-03-31, 2026-08-27, 2026-11-16); outcomes crossing one are flagged | Revision history |
| IDs at 36 months | Kept, with the retention job able to switch to keyed hashes | Q7 default; question in the application |
| Time | All new jobs take `TimeProvider` | The existing poller reads the wall clock directly, which makes day-boundary tests hard |
| Format ratings | Seeded as `proposed`, confirmed by the owner in slice 2 | Q6 default |
