# Section 04: Public-data seam, error codes and synthetic fixtures

## What this section builds

The Format Predictor follows a fair sample of brand-new, small YouTube channels and estimates each content format's odds of reaching 1k, 10k or 100k views. Until YouTube approves PBA as an audited analytics client, nothing may call YouTube for other channels' data. Everything before slice 6 runs on obviously fake synthetic data.

This section builds the single seam that all public-channel data comes through, plus the synthetic world behind it:

1. **`IPublicChannelDataSource`**, its request and response records, and the stable error codes its failures carry. Later sections wrap this interface (the quota meter and the approval gate in section 05) and call it (the collector in slice 2).
2. **`SyntheticWorld`**: a seeded, deterministic, immutable generator of `FIXTURE_` channels and uploads with controllable traits. It holds per-video views internally, even though the interface never exposes them.
3. **`FixturePublicChannelDataSource`**: an `IPublicChannelDataSource` that answers from a `SyntheticWorld`, behaving like the YouTube Data API where it matters (paging, date order, missing channels left out, a cap of 50 IDs).

**Out of scope here.** These belong to other sections:
- quota metering, `QuotaGuard`, `QuotaDay` and the approval gate (section 05);
- `PublicChannelDataSourceFactory`, DI registration and the composition and architecture tests (section 05);
- the view-blindness enrolment test (section 09; it *uses* `SyntheticWorld`);
- the slice 3 video methods (`GetVideoStatsAsync` / `GetVideoDetailsAsync`), which are not added now.

## Dependencies

- **Depends on section 01 (domain model):** the `DataSource` enum in `src/PBA.Domain/Enums/DataSource.cs`, with values `Unknown` (0, treated as live), `Fixture` and `YouTubeApi`. Use it by reference; don't redefine it.
- **Existing code used:** `PBA.Domain.Common.Result` / `Result<T>` (`src/PBA.Domain/Common/Result.cs`). It has `IsSuccess`, `Errors` (`IReadOnlyList<string>`), `FailureType` and `Value`, with factories such as `Result<T>.Success(value)` and `Result<T>.Fail(params string[] errors)`. It has **no** error-code field, so this section defines how codes are carried (below).
- **Blocks section 05.** The meter, gate and factory wrap this interface and branch on these error codes. Section 09's evaluator also branches on `QuotaRefused`, `QuotaExceeded` and `RateLimited`.
- Can be built in parallel with sections 02 and 03. It touches no EF entities, options or migrations.

## Ground rules that apply here

- **Public repo.** No keys and no real data. Every synthetic ID (channel, video, uploads playlist) starts with `FIXTURE_`. A database check constraint (section 02) rejects `Source = Fixture` rows without that prefix, so the world must never produce one.
- **No wall clock.** All time comes from an explicit anchor instant or an injected `TimeProvider`. No `DateTimeOffset.UtcNow`, `DateTime.Now` or `Guid.NewGuid()` anywhere in these types.
- **Deterministic.** All randomness comes from `new Random(seed)`, which is stable for a given seed. No ordering may depend on `string.GetHashCode()` (randomised per process) or on dictionary or hash-set enumeration order. Sort explicitly, using ordinal comparison as the tie-breaker.
- Warnings are errors. Test names follow `Method_Scenario_Result`. xUnit 2.9.3 and Moq are available.
- `PBA.Infrastructure` already has `InternalsVisibleTo("PBA.Infrastructure.Tests")`, so test-only helpers may be `internal`.

---

## Tests first

File: `tests/PBA.Infrastructure.Tests/FormatPredictor/FixturePublicChannelDataSourceTests.cs`. You may split it into a `SyntheticWorldTests.cs` if you prefer one class per subject.

Time is fixed with the existing `FixedClock` (`tests/PBA.Infrastructure.Tests/Publishing/FixedClock.cs`, an `internal sealed class FixedClock(DateTimeOffset now) : TimeProvider` in namespace `PBA.Infrastructure.Tests.Publishing`). No test reads the wall clock and no test makes a network call. Write each test, watch it fail, then implement.

- **`SyntheticWorld_SameSeed_SameChannels`**
  - Generate two worlds from equal `SyntheticWorldSpec`s (same seed, anchor and queries).
  - Assert the channel lists are equal element by element: IDs, uploads-playlist IDs, account-created times, subscribers, queries and vanish times.
  - Assert each channel's uploads are equal: video IDs, publish times and views.
  - Also generate a world with a different seed and assert it differs, so the test can't pass on a constant world.

- **`SyntheticWorld_AllIdsCarryFixturePrefix`**
  - Generate a world.
  - Assert every channel ID, uploads-playlist ID and video ID starts with `FIXTURE_` (ordinal comparison).
  - Second half: `SyntheticWorld.FromChannels` given a hand-built channel whose ID, playlist ID or any video ID lacks the prefix throws `ArgumentException`. One case per ID kind. This makes the prefix a structural guarantee rather than a convention.

- **`FixtureSource_SearchHonoursPublishedAfterAndDateOrder`**
  - Build a world where one query matches videos spread both before and after a chosen `PublishedAfter`, with more than one page of matches.
  - Page through `SearchVideosAsync` until `NextPageToken` is null.
  - Assert that every hit's video has a publish time at or after `PublishedAfter` and at or before the clock's now, and that hits are strictly newest first across page boundaries (ties broken by video ID, ordinal).
  - Assert every in-window video for that query appears exactly once.
  - Assert a query no channel carries returns a successful, empty page with a null token.

- **`FixtureSource_GetChannels_MoreThan50Ids_Fails`**
  - Call `GetChannelsAsync` with 51 IDs.
  - Assert the result is a failure whose code (`PublicChannelErrorCodes.CodeOf(result)`) is `Upstream`.
  - Exactly 50 IDs succeeds.

- **`FixtureSource_VanishedChannel_OmittedFromGetChannels`**
  - Build a world with three channels: one that never vanishes, one with `VanishedAt` before the clock's now, and one with `VanishedAt` after it.
  - `GetChannelsAsync` with all three IDs plus one unknown `FIXTURE_` ID succeeds and returns only the first and third, in request order, with facts matching the world: account created, subscribers (null when hidden), video count and uploads-playlist ID.
  - `GetUploadsPageAsync` on the vanished channel's playlist fails with `NotFound`.
  - Advancing the clock past the third channel's `VanishedAt` (a new `FixedClock` and a new source over the same world) omits it too. This is how section 09 makes a channel disappear between runs.

- **`FixtureSource_UploadsPages_NewestFirst_EndWithNullToken`**
  - Use a channel with 120 uploads published by now, plus some scheduled after now.
  - Page through `GetUploadsPageAsync`. Assert the page sizes are 50, 50, 20, that the last token is null, and that items are newest first with the video's own publish time.
  - Assert no future upload appears, and that the total equals the `VideoCount` that `GetChannelsAsync` reports for that channel.
  - An unknown playlist ID fails with `NotFound`. A malformed page token fails with `Upstream`.

These six are the full test list for this section. The view-blindness test that varies views between twin worlds belongs to section 09, but `SyntheticWorld` must support it (see "Twin worlds" below).

---

## Implementation

### 1. The seam: `src/PBA.Application/Common/Interfaces/IPublicChannelDataSource.cs`

It covers only what slices 1–2 need. Slice 3 adds the video methods later.

```csharp
public interface IPublicChannelDataSource
{
    DataSource Source { get; }
    Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct);           // Search bucket
    Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct); // <= 50, Shared
    Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct); // Shared
}
```

The bucket comments matter to section 05. Search costs one call in the `Search` bucket; a channels call and an uploads page cost one unit each in the `Shared` bucket. Give the interface an XML doc comment saying four things:
- it is the only path to other channels' public data;
- every live implementation must be wrapped by the gate and the meter;
- nothing in the FormatPredictor code may reach YouTube any other way;
- the records deliberately carry no view counts and no titles.

### 2. The records: `src/PBA.Application/Common/Interfaces/PublicChannelRecords.cs`

Keep these exactly as specified. The comments are load-bearing.

```csharp
public sealed record SearchRequest(string Query, DateTimeOffset PublishedAfter, string? PageToken);   // always date order
public sealed record SearchPage(IReadOnlyList<SearchHit> Hits, string? NextPageToken);
public sealed record SearchHit(string VideoId, string ChannelId);
public sealed record ChannelFacts(string ChannelId, DateTimeOffset AccountCreatedAt, long? Subscribers,
                                  long VideoCount, string UploadsPlaylistId);          // no views, no title, by design
public sealed record UploadsPage(IReadOnlyList<UploadItem> Items, string? NextPageToken);
public sealed record UploadItem(string VideoId, DateTimeOffset VideoPublishedAt);    // the VIDEO's publish time, not the playlist-add time
```

- `SearchRequest` has no order parameter because discovery is **always** date-ordered. Relevance-ordered discovery is deliberately not built; it would add a winner-biased path.
- `ChannelFacts.Subscribers` is null when the channel hides its count. The real API rounds to three significant figures.
- `UploadItem.VideoPublishedAt` is the video's own publish time. The live client in slice 6 reads `contentDetails.videoPublishedAt`, not the playlist item's `publishedAt`.
- This file holds several small records. That's an accepted exception to one-type-per-file, because the plan names this file explicitly.

### 3. Error codes: `src/PBA.Application/Common/Interfaces/PublicChannelErrorCodes.cs`

`Result` has no code field, so the convention is:

- **A failure from any `IPublicChannelDataSource` implementation or wrapper carries its code as `Errors[0]`.** An optional human-readable detail goes in `Errors[1]`.
- Every code is built with `Result<T>.Fail(code, detail)`, so `FailureType` is always `General`. Consumers branch on the code, never on `FailureType` or message text.

```csharp
public static class PublicChannelErrorCodes
{
    public const string QuotaExceeded = "QuotaExceeded";          // Google's quotaExceeded; closes that bucket for the quota day (section 05)
    public const string RateLimited = "RateLimited";              // rateLimitExceeded / userRateLimitExceeded; call fails, bucket stays open
    public const string NotApproved = "NotApproved";              // approval gate refused; inner source never called
    public const string QuotaRefused = "QuotaRefused";            // our own ceiling refused the reservation; nothing written
    public const string RetentionUnhealthy = "RetentionUnhealthy"; // collector refuses: retention stale or failing
    public const string NotFound = "NotFound";                    // the requested playlist/item does not exist (or no longer does)
    public const string Upstream = "Upstream";                    // any other upstream failure, including invalid requests

    public static Result<T> Failure<T>(string code, string? detail = null);   // Result<T>.Fail(code) or Fail(code, detail)
    public static string? CodeOf(Result result);                               // null on success; Errors[0] on failure
}
```

- `Failure<T>` should reject a code that isn't one of the seven constants (`ArgumentException`), so a typo can't create an eighth code that nobody branches on.
- `CodeOf` returns null for a success. For a failure it returns `Errors[0]` (or null if `Errors` is empty, which no seam implementation produces).
- The fixture source uses `NotFound` and `Upstream`. The other codes are produced by section 05's wrappers and the collector, and are defined here so the whole seam shares one vocabulary.

### 4. `SyntheticWorld` and its parts: `src/PBA.Infrastructure/Services/FormatPredictor/`

These live in `src`, not the test project, because section 05's factory resolves the fixture source in the real container when `FormatPredictor:Source = Fixture`.

Files, one type each:

- `SyntheticVideo.cs`

  ```csharp
  public sealed record SyntheticVideo(string VideoId, DateTimeOffset PublishedAt, long Views);
  ```

- `SyntheticChannel.cs`

  ```csharp
  public sealed record SyntheticChannel(
      string ChannelId,
      string UploadsPlaylistId,
      DateTimeOffset AccountCreatedAt,
      long? Subscribers,                         // null = hidden
      IReadOnlyList<string> Queries,             // search queries that find this channel's videos; may overlap across formats
      DateTimeOffset? VanishedAt,                // null = never vanishes; at/after this instant the API stops returning it
      IReadOnlyList<SyntheticVideo> Uploads);    // any order; the source sorts
  ```

- `SyntheticWorldSpec.cs`: generation parameters for `Generate`. Every member is init-only, and the defaults give a mixed, realistic population.
  - `int Seed`
  - `DateTimeOffset Anchor`: the "now" the generated ages are relative to
  - `IReadOnlyList<string> Queries`
  - `int ChannelCount`
  - `double ExtraQueryProbability`: the chance a channel also matches a second query, which produces cross-format overlap
  - `double HiddenSubscriberFraction`
  - `double VanishedFraction`
  - ranges for account age in days, the delay from account creation to first upload, upload count, days between uploads, subscriber count and views per video

  The defaults must produce every enrolment outcome section 09 needs:
  - channels well under and well over 25,000 subscribers;
  - hidden subscriber counts;
  - channels with fewer than 3 uploads;
  - first uploads both under and over 120 days old;
  - accounts that predate the first upload by more than 365 days (reused accounts);
  - a few channels whose upload count exceeds the paging cap;
  - some vanished channels, both before and after the anchor.

- `SyntheticWorld.cs`

  ```csharp
  public sealed class SyntheticWorld
  {
      public int Seed { get; }                                   // logged by tests for reproduction
      public IReadOnlyList<SyntheticChannel> Channels { get; }   // stable order

      public static SyntheticWorld Generate(SyntheticWorldSpec spec);
      public static SyntheticWorld FromChannels(IEnumerable<SyntheticChannel> channels, int seed = 0);

      /// Twin world for the view-blindness test: same channels, same uploads, same everything,
      /// except each video's Views is multiplied by a factor drawn from Random(viewSeed) in [0, 1000],
      /// with roughly zeroFraction of videos set to 0.
      public SyntheticWorld WithScaledViews(int viewSeed, double zeroFraction);

      public SyntheticChannel? FindChannel(string channelId);
      public SyntheticChannel? FindByUploadsPlaylist(string uploadsPlaylistId);
  }
  ```

Behaviour the implementation must guarantee:

- **Immutable.** No mutators. `WithScaledViews` returns a new world. Time-dependent facts (existence, which uploads are published, video count) are not stored as "current". The source derives them from `TimeProvider` (section 5 below), so tests move the world forward by moving the clock.
- **`Generate` is deterministic:**
  - A single `Random(spec.Seed)` draws every non-view trait, channel by channel, in a fixed order.
  - IDs are derived from the seed and an index, for example `FIXTURE_UC{seed}_{index:D5}`, `FIXTURE_UU{seed}_{index:D5}` and `FIXTURE_v{seed}_{index:D5}_{n:D4}`, so they are unique and readable.
  - Every instant is `spec.Anchor` plus or minus drawn offsets.
- **Views use their own stream.** Per-video views come from a separate `Random` derived from the seed, for example `new Random(unchecked(spec.Seed * 31 + 7))`. Changing views, or `WithScaledViews`, therefore never shifts any other trait. This independence is what lets section 09 claim the two worlds "differ only in views".
- **`WithScaledViews` is deterministic for its seed.** It iterates videos in a stable order (channel order, then upload order as stored) and keeps every other field identical by reference or value.
- **Queries are assigned explicitly:**
  - Each generated channel gets one query drawn from `spec.Queries`, plus, with probability `ExtraQueryProbability`, a second, different query.
  - Matching is ordinal, case-insensitive and exact on the query string.
  - Hand-built channels set `Queries` directly, which is how section 08 builds "one channel found by two formats' queries".
  - Whoever builds the world for a running app (composition, section 05/08) supplies the query list, normally the active format queries.
- **`FromChannels` validates its input:**
  - every channel ID, playlist ID and video ID starts with `FIXTURE_` (ordinal);
  - channel IDs, playlist IDs and video IDs are each unique across the world.

  It throws `ArgumentException` naming the offending ID. `Generate` builds its world through the same validation.
- **`VideoCount` agrees with the uploads by default.** Section 5 below makes this structural: video count is derived from uploads published by now, so there is no separate field to fall out of sync. A large video count means many uploads. That's fine in memory, but keep the default spec's high-count channels to a handful.
- **Subscribers are reported exactly as configured**, without rounding to three significant figures. This lets tests hit the exact 24,999 and 25,000 boundaries. Say so in the doc comment.

The class doc comment should state what this type is for:
- a seeded, deterministic generator of obviously fake `FIXTURE_` channels;
- the only data any test or pre-slice-6 run sees;
- views are held internally so the view-blindness test can vary them, even though `IPublicChannelDataSource` never exposes them.

### 5. `FixturePublicChannelDataSource`: `src/PBA.Infrastructure/Services/FormatPredictor/FixturePublicChannelDataSource.cs`

```csharp
public sealed class FixturePublicChannelDataSource(SyntheticWorld world, TimeProvider timeProvider) : IPublicChannelDataSource
{
    public const int PageSize = 50;        // YouTube's maxResults for search and playlistItems
    public const int MaxChannelIds = 50;   // channels.list id limit

    public DataSource Source => DataSource.Fixture;

    public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct);
    public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct);
    public Task<Result<UploadsPage>> GetUploadsPageAsync(string uploadsPlaylistId, string? pageToken, CancellationToken ct);
}
```

Read `now` once per call via `timeProvider.GetUtcNow()`. Throughout, a channel **exists at `now`** when `AccountCreatedAt <= now` and (`VanishedAt` is null or `VanishedAt > now`). A video **is public at `now`** when `PublishedAt <= now`.

**`SearchVideosAsync`**
- Candidates are videos that:
  - belong to channels existing at `now` whose `Queries` contain `request.Query` (ordinal, case-insensitive);
  - satisfy `PublishedAfter <= PublishedAt <= now`.
- Order by `PublishedAt` descending, then `VideoId` ordinal ascending, for a deterministic tie-break.
- Pages hold `PageSize` hits. `NextPageToken` is null on the last page.
- An unknown query returns a successful empty page.
- Page tokens are opaque strings that encode an offset (for example `FIXTURE_PAGE_100`). A token that doesn't parse, or is out of range, returns `Failure(Upstream, ...)`. This mirrors Google rejecting an invalid token as a bad request.

**`GetChannelsAsync`**
- More than `MaxChannelIds` IDs returns `Failure(Upstream, "channels.list accepts at most 50 ids")`, mirroring Google's 400 for an invalid request. This is the code the `MoreThan50Ids` test asserts.
- An empty list is a successful empty list.
- Otherwise return `ChannelFacts` for each requested ID that exists at `now`, in request order, with duplicates returned once. Unknown and vanished IDs are **left out, not errors**, which matches how `channels.list` behaves. The evaluator (section 09) treats a missing channel as `Vanished`.
- `VideoCount` is the number of the channel's uploads that are public at `now`.

**`GetUploadsPageAsync`**
- An unknown playlist ID, or a channel that doesn't exist at `now` (including vanished), returns `Failure(NotFound, ...)`, mirroring `playlistNotFound`.
- Items are the channel's uploads public at `now`, ordered by `PublishedAt` descending then `VideoId` ordinal. Pages hold `PageSize` items, with a null `NextPageToken` on the last page. Tokens and invalid-token handling work as in search.
- `UploadItem.VideoPublishedAt` is the video's `PublishedAt`.

**General**
- Honour `ct` with `ct.ThrowIfCancellationRequested()` at entry.
- Return completed tasks (`Task.FromResult`); there is no I/O.
- The source never fails except as stated above. It does not simulate quota or rate-limit errors. Tests that need those use hand-written fakes, per the test conventions ("the only data source in any test is `FixturePublicChannelDataSource` over `SyntheticWorld`, or a hand-written fake").
- **No views anywhere.** Nothing in this class reads `SyntheticVideo.Views`. The records it returns have no field that could carry them.

---

## Files

Create:

```
src/PBA.Application/Common/Interfaces/IPublicChannelDataSource.cs
src/PBA.Application/Common/Interfaces/PublicChannelRecords.cs
src/PBA.Application/Common/Interfaces/PublicChannelErrorCodes.cs
src/PBA.Infrastructure/Services/FormatPredictor/SyntheticVideo.cs
src/PBA.Infrastructure/Services/FormatPredictor/SyntheticChannel.cs
src/PBA.Infrastructure/Services/FormatPredictor/SyntheticWorldSpec.cs
src/PBA.Infrastructure/Services/FormatPredictor/SyntheticWorld.cs
src/PBA.Infrastructure/Services/FormatPredictor/FixturePublicChannelDataSource.cs
tests/PBA.Infrastructure.Tests/FormatPredictor/FixturePublicChannelDataSourceTests.cs
```

Modify: nothing. DI registration is section 05's job.

## Done when

- The six tests above pass under `dotnet test PBA.slnx`, and the build has no warnings, since warnings are errors.
- Every ID the world can produce carries `FIXTURE_`, and `FromChannels` refuses any that doesn't.
- Two worlds from one seed are identical. `WithScaledViews` changes only `Views`.
- No type in this section reads the wall clock, creates GUIDs or depends on hash ordering.
