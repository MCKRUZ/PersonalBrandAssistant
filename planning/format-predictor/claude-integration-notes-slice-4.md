# Slice 4 plan: review integration notes

## Round 1 (independent plan review, 2026-12-23): 14 important, 6 nits

| # | Finding | Decision |
| --- | --- | --- |
| I1 | The result and status revealed agreement while the sample was open, so answers could be tuned to the LLM. | Open samples show progress only, in both the result query and the status block. Tested. |
| I2 | The sample drew only successfully labelled videos, leaving out the hard cases. | Eligible = labelled **or exhausted**; an LLM failure is a disagreement on both fields. |
| I3 | Videos from one channel are correlated, so the range was too tight. | At most one video per channel; the page states the independence assumption. |
| I4 | Items cascaded from labels and videos, so closed samples could shrink silently. | The LLM's answer is copied onto the item at draw time; the video FK sets null; the result is frozen on the sample at close; deleted items count as excluded. |
| I5 | The title can be refreshed between labelling and the check. | `VideoRowWriter` marks `TitleChangedAt` on the label when a refresh brings a different title (compared in memory, nothing stored). Changed labels are not drawn; an item whose title changed before an answer is excluded. |
| I6 | One sweeper delete was named for three tables; the sample had no deletion path. | Three deletes, children first; item cascades from sample; a sweeper test per table. |
| I7 | Format names and descriptions can change without a version bump. | `PromptHash` on each row; a run on a version with a different hash labels nothing and reports `PromptDrift`. The owner's dropdown lists every format active when the version labelled. |
| I8 | The gate passed with 50 answers, a shrunken sample, or a redrawn sample. | Close refused while answerable items are open; `InsufficientAnswers` below 80% of the requested size; one closed sample per version; every sample listed; gate order fixed. Slice 5 must refuse an unpassed version (recorded). |
| I9 | The owner's page lacked the definitions the LLM saw; story types overlapped. | The page shows each format's description and the story types' meanings; one precedence rule in both. Story types reduced to 7 (`NotAStory` folded into `Other`). |
| I10 | The `IdeaAnalyzer` pattern logs titles and response text. | Logs carry IDs, codes and counts only; capturing-logger test. |
| I11 | One outage would use up attempts for every video. | Only bad answers count toward the cap; transport failures counted separately and three in a row stop the run. |
| I12 | No spend cap across restarts; attempts lost on a mid-call crash; no wall-clock limit; reasoning tokens; provider retention. | Daily cap counted from the database; the attempt is saved before the call; `MaxRunMinutes`; reasoning tokens and OpenRouter's logging settings listed as unverified risks to measure in slice 6. Fixture data uses a stand-in labeller, so no tokens are spent before then. |
| I13 | `Enum.TryParse` accepts numbers and combined values; a `none` format key would collide; prose before JSON. | Explicit name map; numeric and combined values rejected; seed loader rejects a `none` key; parser takes the first JSON object. |
| I14 | The client can't report which model answered. | Column renamed `RequestedModel`. |
| N1 | `TextGoneUnlabelled` mixed in videos awaiting their first details read. | Split into `AwaitingText` and `TextGoneUnlabelled`. |
| N2 | Vanished videos keep text until the next retention pass. | Candidates exclude vanished videos with the sweeper's predicate. |
| N3 | Fixture titles carry no format signal; labelling them with an LLM spends tokens on noise. | `FixtureVideoLabeller` for the fixture source, deterministic, with fixed rejected and failed shares. |
| N4 | Handlers need labelling settings that `FormatPredictorSettingsView` doesn't carry. | Added to the Changed list. |
| N5 | One open sample needs a partial unique index; the draw must sort first. | Partial unique index; both draws sort by ID before the seeded shuffle. |
| N6 | Idea scorer temperature is 0.1, not 0; the step doc and test name need the fifth step. | Q15 wording fixed; doc and test in the Changed list. |

Also changed outside the review: Q15's model. `google/gemini-2.5-flash` is not in OpenRouter's model list (checked 2026-12-23), so the proposal is `google/gemini-3.5-flash-lite` with prices from that list.

## Round 2 (fresh reviewer, plan revision 2)

All seven important findings were taken. Revision 3 holds the changes.

| # | Finding | Change |
| --- | --- | --- |
| R2-I1 | The daily cap counted label rows touched today, not calls, so retries on one row were invisible. | New `LabellingCall` table (Own), one row saved before each call. The cap and "calls used today" count it. |
| R2-I2 | Empty replies (safety blocks) and HTTP 400s throw like transport failures, so one bad video could be retried forever and trip the three-in-a-row stop every day. | `Calls` counter on the label row, saved before each call, capped by `MaxCallsPerVideo` (6), after which the row is exhausted. Videos with failed calls sort after fresh ones. The fixture labeller's failures depend on the call number so recovery is exercised. |
| R2-I3 | `TitleChangedAt` on label rows missed labels created after the change and marked rows of other versions. | Moved to `CohortVideo.TitleChangedAt`; a label is title-changed when the video's mark is later than `LabelledAt`. Re-creating a deleted text row also sets the mark. |
| R2-I4 | "Formats active when the version was labelled" had no stored source. | `LabellerVersionRecord` (Own): prompt hash and format IDs, written on the first run. Drift and answer validation read it. |
| R2-I5 | One closed sample per version could waste a version on a sample too small to pass. | A live draw needs at least `CheckSize` eligible channels; a redraw is allowed after an `InsufficientAnswers` close. |
| R2-I6 | Caps equal to the arrival rate (500 a day) mean a backlog never clears. | `MaxCallsPerDay` 2,000, `MaxRunMinutes` 90; status shows the oldest pending video's age. |
| R2-I7 | The gate lived on a Derived row that expires, after which slice 5 couldn't tell whether a version passed. | The gate is copied onto `LabellerVersionRecord`, kept indefinitely. A missing gate means not passed. |
| R2-N1 | `GetHashCode` is not stable across processes. | SHA-256 for the fixture labeller's choice and the prompt hash. |
| R2-N2 | Risk 7 asserted the default models are broken from one list read. | Reworded as unconfirmed, with the production-log check named. |
| R2-N3 | Items dropping out after the draw were folded into the excluded count. | `DroppedAt` and `DropReason` on items; the result reports them apart. |
| R2-N4 | "One closed sample per version" ignored the source. | Scoped to live sources; fixture samples can be redrawn. |
| R2-N5 | The fixture labeller paid the delay and the daily cap for no call. | It skips both. |

Also changed outside the review: `ChannelFormatRule` lost its 60-day filter. `TrackingStep.RegisterAsync` only registers videos published inside the channel's window, so the filter could never remove anything.
