# Slice 4 review brief: labelling and the 100-item hand check

Branch `format-predictor/slice-4` (stacked on `format-predictor/slice-3`), not pushed. 25 commits after slice 3.
Full suite: 1,958 of 1,958 tests pass (Migration 9, Infrastructure 1,095, Application 741, Api 113). The hand-check
page also has 18 frontend tests, all passing.

## The one thing to know

The slice's own finish line is "agreement is at least 85%". That can't be measured yet. Real labels need real
videos, and live collection is slice 6, which needs your approval first. Everything was run on made-up fixture
videos. In the local browser check I answered the 100 items by copying the labeller's answers and changing some on
purpose, so the 88% format and 85% story-type agreement only show the counting and the ranges work. The workflow is
proven; the labels are not. The real check happens once live data exists.

## What was built

- An AI labeller tags each video's format and story type through the app's central AI layer (OpenRouter). Off by
  default (`FormatPredictor:Labelling:Enabled = false`). Every call is recorded before it is made, with a daily cap,
  a run-time cap, per-video caps and a stop after three failures in a row.
- The blind hand check at `/format-predictor/label-check`: 100 videos, one per channel, drawn at random. You see
  the title and length but not the labeller's answer. After you close the check, the result shows agreement for
  format, story type and both, each with its 90% range, plus every disagreement.
- The format predictor status report gains a labelling block, including a warning when the labeller's instructions
  changed since the version was first used.

## Where the build differs from the plan

Recorded in `planning/format-predictor/claude-plan-slice-4.md` section 11. The one that matters most: a video is
only labelled once its length is known. Without this, every new video was labelled with no length, while your hand
check would show the length, so you would judge with more than the labeller had. Found in the browser check.

## Review

Two rounds, converged. Round 1 found one important problem: a crash at the wrong moment could buy a video one call
past its cap. Fixed test-first. Round 2 found only small things. I fixed those plus the same problem for the attempt
limit, which the reviewer marked as older than this change. I fixed it here because it is in slice-4 code and is
the same kind of bug. I checked every limit in the labelling settings: the daily cap and run-time cap were already
checked before each call.

Recorded, not fixed (small, single-owner tool):
- Two hand-check requests sent at the same moment can return a server error instead of a clean refusal.
- Videos whose title changed before slice 4 have no change date, so a changed title from that time isn't caught.
- If only failing videos are left, the three-failures stop fires once a day.
- On a local Windows database whose labeller version was recorded before commit 95740b7, the status report will
  show "instructions changed" until the version is bumped. The Mac Mini (Linux) is unaffected.

## Open items for you (in order of weight)

1. Approve slice 4, then I open its PR stacked on slice 3.
2. PRs #65 (slices 0-2) and #66 (slice 3) are still open on GitHub as of 2026-12-23. Merge #65 first.
3. Before any deploy: apply `scripts/migrate-add-format-predictor.sql`, then `-tracking.sql`, then
   `-labelling.sql`, then `scripts/confirm-format-ratings.sql`; check tzdata in the API image.
4. The AI layer logs OpenRouter's error replies in full (plan Risk 8). They may echo a title. Older code, not
   changed here.
5. `google/gemini-2.5-flash` was not in OpenRouter's model list when I checked on 2026-12-23, so other app
   features whose default is an older model may be failing quietly. Check the production logs. The labeller uses
   `google/gemini-3.5-flash-lite`, which is in the list.
6. The idea scorer loses its retry count when it hits an exception (older code).
7. The API has no sign-in on any endpoint (older, app-wide).
8. Whether `Publishing:YouTube:ApiKey` is in the same Google project as the format predictor's key.
9. Q10 and Q11 (open, in `planning/format-predictor/claude-interview.md`), and my recorded picks for Q12 to Q15
   (story-type list, how 85% is measured, a channel's format, labelling model and spend), in the table at the top
   of `planning/format-predictor/claude-plan-slice-4.md`.
