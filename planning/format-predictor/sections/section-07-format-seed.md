# Section 07: Format seed (format-definitions.json and FormatDefinitionSeedService)

## What this section delivers

This section delivers the Format Predictor's list of YouTube content formats. It has two parts:

1. `src/PBA.Infrastructure/Data/Seed/format-definitions.json`: 45 faceless formats. Each has 1 to 3 search queries, an expected length and **proposed** ratings for AI feasibility and work per video. Some plain formats are included on purpose.
2. `FormatDefinitionSeedService`, which runs once at startup. It inserts every format whose `Key` is not yet in the database, and it never changes, reactivates or deletes an existing row.

The formats are the study's **sampling strata**. Section 08's discovery step searches each active format's queries and assigns every newly found channel to the format whose query found it first.

**Depends on:**
- section-01-domain-model: the `FormatDefinition` entity and the `FormatLength` and `RatingStatus` enums.
- section-02-persistence: the `FormatDefinitions` table and `DbSet` on `IAppDbContext`, plus the unique index on `Key`.
- section-05-quota-and-gate, for one thing only: this section registers its services inside `AddFormatPredictorDependencies()` in `src/PBA.Infrastructure/DependencyInjection.cs`, which section 05 creates. Slice 1 (sections 01 to 06) is finished before slice 2 starts, so that method already exists.

**Blocks:** section-08-discovery-collector, which needs formats in the database to plan searches.

**Not in this section:** discovery, the planner and the collector (section 08). There is also no UI for editing formats or confirming ratings. The owner edits rows directly in this slice.

## Background

PBA (Personal Brand Assistant) is a self-hosted .NET 10 and Angular 19 app with a single user, its owner. The Format Predictor answers one question for each of about 40 YouTube content formats: *if a brand-new, small, faceless channel starts in this format today, what is the chance its typical video passes 1,000, 10,000 or 100,000 views by day 14, and how sure are we?* It answers by following a fair sample of genuinely new channels from the day they are found, counting failures as well as successes. Slices 1 and 2 run only on synthetic fixture data.

Points from the plan that shape this section:

- **Format definitions are `Own` data.** They are PBA's own configuration, not YouTube data. They have no 30-day clock, and retention keeps them indefinitely (section 06). Seeding them is harmless with every flag off, so **the seed runs whether or not `FormatPredictor:Enabled` is true.**
- **Plain formats are included on purpose.** Examples are "slideshow of public-domain photos with captions" and "silent screen recording". The study has to be able to show that exciting formats don't necessarily win. A list made only of exciting formats would bias the frame before any data arrives.
- **The ratings are proposals.** `AiFeasibility` and `WorkPerVideo` (each 1 to 5) are shown beside the odds and never blended into them. The owner confirms them before any results are shown (owner question Q6). Confirmation happens in the database by setting `RatingStatus = ConfirmedByOwner`, never in the file. So every row the seed inserts is `Proposed`.
- **The owner can edit formats.** They may change queries, ratings or descriptions, or deactivate a format (`IsActive = false`). The seed must never undo any of that.
- **Stratum is not the analysed format.** The format whose query first found a channel is only its sampling stratum. Its analysed format comes from labels in a later slice. That is why queries should be specific to their format and must not repeat across formats.

### The `FormatDefinition` entity (from section 01; do not change it)

Namespace `PBA.Domain.Entities.FormatPredictor`:

- `Guid Id` (init, defaults to `Guid.NewGuid()`)
- `required string Key`: unique slug, max 100 characters (section 02)
- `required string Name` (max 200), `required string Description` (unbounded): set
- `FormatLength ExpectedLength`: set. Values `LikelyShort = 0`, `Long = 1`, `Either = 2`
- `IReadOnlyList<string> SearchQueries = []`: set; jsonb, 1 to 3 queries
- `int AiFeasibility`, `int WorkPerVideo`: set; 1..5. The domain type does not enforce the range.
- `RatingStatus RatingStatus`: set. Values `Proposed = 0`, `ConfirmedByOwner = 1`
- `bool IsActive`: set
- `DateTimeOffset CreatedAt`: the retention clock field. It has no wall-clock default, so the caller always sets it.

Related limits from section 02: `DiscoveryRun.Query` is capped at 500 characters, and every search query is copied into that column. `FormatDefinition.Key` has a **unique index**. `FormatDefinition` is `Restrict` on delete, because deleting a format must never delete a cohort.

## Decisions this section makes (the plan is silent, or the plan and the codebase disagree)

1. **Location: `src/PBA.Infrastructure/Services/FormatPredictor/`, not `src/PBA.Infrastructure/Seeding/`.** The three existing seeders (`FeedSeedService`, `IdeaSourceSeedService`, `BrandRankingProfileSeedService`) live in `Seeding/`. The plan's file list puts this one with the rest of the feature, and that is the better place. Section 05's architecture test (`Architecture_FormatPredictorNeverReferencesOAuthClientOrGoogleSdk`) finds feature types by the FormatPredictor namespaces. Keeping every Format Predictor type in one namespace keeps that scan complete and keeps the feature in one place. The interface still follows the existing convention: `IFormatDefinitionSeedService` goes in `src/PBA.Application/Common/Interfaces/`, so Program.cs resolves it the way it resolves the other seeders. The split between `Seeding/` and feature folders is worth a separate cleanup decision; this section does not move the existing seeders.
2. **The seed data is a JSON file copied to the output directory.** The repo already ships a non-code file this way: `Transformers\templates\blog-post.template.html` is a `<Content>` item with `CopyToOutputDirectory=PreserveNewest` in `PBA.Infrastructure.csproj` and is read through `AppContext.BaseDirectory` (see `BlogConnectorOptions`). That copy flows to referencing projects' output, which `BlogFormatterTests` in `PBA.Infrastructure.Tests` relies on. Use the same mechanism. Without the csproj edit, the API image would contain no seed file, and the seed would fail at every startup.
3. **The file is read through an injectable source.** `IFormatDefinitionSource` returns the parsed list. The production implementation reads the file; tests pass in in-memory lists. `Seed_AddsMissing_NeverOverwritesOwnerEdits` needs a second run in which a new key appears, and that can't be done if the service always reads the real file.
4. **Enums are strings in the JSON**, parsed with `JsonStringEnumConverter`, so the file stays readable and editable by hand.
5. **"Deliberately plain" is a JSON-only flag.** `deliberatelyPlain` lives on the seed DTO and is **not** mapped to the entity. Adding a column would change section 01's agreed shape and section 02's migration. The flag records the intent in the file, and the file test asserts it. If a later slice wants to label plain formats in results, that slice adds the column.
6. **The file carries no `ratingStatus`.** The service always writes `RatingStatus.Proposed`, because confirmation is an owner act in the database (Q6) and a file edit must not be able to claim it.
7. **The clock comes from the injected `TimeProvider`.** `CreatedAt` is set from it. `TimeProvider.System` is already registered as a singleton (`src/PBA.Infrastructure/DependencyInjection.cs`, around line 220). Do **not** copy `BrandRankingProfileSeedService`'s `DateTimeOffset.UtcNow`. The plan's ground rule is that no new code reads the wall clock.
8. **Startup wiring is a Program.cs scope block, not a hosted service.** Hosted services start inside `app.Run()`. A hosted seeder could therefore race section 08's collector, which needs formats in the database. The pre-`Run` block in Program.cs (the existing `BrandRankingProfile` pattern) completes before any hosted service starts.
9. **Tests live in `tests/PBA.Infrastructure.Tests/FormatPredictor/`**, as the plan's test conventions say for services over EF. The existing seeder tests live in `tests/PBA.Application.Tests/Infrastructure/`. Follow the plan, because every other Format Predictor service test lives in the Infrastructure tests project. `PBA.Infrastructure.Tests` already receives copied content files, as the blog template shows.
10. **No unique-violation catch.** `BrandRankingProfileSeedService` swallows a Postgres unique violation for a two-host race. PBA now runs on one host, so that race can't happen here. If the insert fails for any reason, the Program.cs catch logs it, and the next startup adds whatever is still missing.

## Seed semantics (exact)

- Match on `Key`, ordinal and case-sensitive. Keys are lowercase kebab-case slugs, which the file test enforces.
- **Insert only keys that are missing.** A new row gets:
  - `Id = Guid.NewGuid()`;
  - `Key`, `Name`, `Description`, `ExpectedLength`, `SearchQueries`, `AiFeasibility` and `WorkPerVideo` from the file;
  - `RatingStatus = Proposed`;
  - `IsActive = true`;
  - `CreatedAt = timeProvider.GetUtcNow()`.
- **Never update an existing row.** This holds even when the file's values for that key have changed. One consequence: editing an existing entry's queries or ratings in the JSON never reaches the database. To change a format that already exists, the owner edits its row. The file only seeds new formats.
- **Never reactivate** a row the owner set to `IsActive = false`.
- **Never delete** a row whose key has left the file. Deleting is also blocked by the `Restrict` foreign keys once channels exist.
- Add all new rows, then call `SaveChangesAsync` **once**. Return the number of rows inserted (0 when nothing is missing), matching the other seeders' `Task<int> SeedAsync(...)` shape.
- A malformed file throws on load: invalid JSON, an unknown enum string, a missing required property or an unknown property. The service doesn't catch it, so it reaches the Program.cs catch and is logged. The file test is what stops a malformed file reaching a build.

## Tests first

File: `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatDefinitionSeedTests.cs`, using xUnit 2.9.3 with `Method_Scenario_Result` names.

- Use the EF InMemory provider with a fresh database name per test, the same `NewContext()` pattern as `BrandRankingProfileSeedServiceTests`. No `ExecuteDeleteAsync`, check constraint or migration is involved, so Postgres is not needed. Note that InMemory does not enforce the unique `Key` index. No test here depends on it.
- Use the settable `FixedClock` test `TimeProvider` (the pattern from `tests/PBA.Infrastructure.Tests/Publishing/FixedClock.cs`, extended with `Advance` in slice 1). No test reads the wall clock.
- File tests load the **real** file through the **real** `JsonFormatDefinitionSource`, reading from `AppContext.BaseDirectory`. That one path proves the csproj copy step, the serializer options and the content together.

### From the test plan

- **`SeedFile_AtLeast40Formats_AllRatingsProposed`**
  - Load the real file through `JsonFormatDefinitionSource`.
  - Assert at least 40 entries.
  - Assert keys are unique (ordinal).
  - Assert each entry has 1 to 3 search queries.
  - Assert `AiFeasibility` and `WorkPerVideo` are each in 1..5.
  - Then run `FormatDefinitionSeedService` over that list into an empty InMemory database. Assert the row count equals the entry count, and that every row's `RatingStatus` is `Proposed`.
- **`SeedFile_IncludesDullFormats`**
  - Load the real file.
  - Assert at least five entries have `DeliberatelyPlain == true`.
  - Assert the plan's two named examples are present and flagged: `public-domain-photo-slideshow` and `silent-screen-recording`.
- **`Seed_AddsMissing_NeverOverwritesOwnerEdits`**
  1. Use a fake `IFormatDefinitionSource` that returns list A (three entries).
  2. Seed, and assert the result is 3.
  3. Through the context, edit one row as the owner would: change `AiFeasibility`, `WorkPerVideo` and `SearchQueries`, set `RatingStatus = ConfirmedByOwner` and `IsActive = false`. Save.
  4. Switch the source to list B: list A, plus one new key, plus different values for the edited key.
  5. Advance the clock and seed again. Assert the result is 1.
  6. Assert, through a **fresh context on the same InMemory database name**:
     - the edited row still has the owner's values, including `ConfirmedByOwner` and `IsActive = false`;
     - the new key exists, with `Proposed`, `IsActive = true` and `CreatedAt` equal to the advanced clock time;
     - the untouched rows' `CreatedAt` values are unchanged.

### Added by this section

- **`SeedFile_FieldsWithinSchemaLimits`**. For every entry in the real file:
  - the key matches `^[a-z0-9]+(-[a-z0-9]+)*$` and is at most 100 characters (section 02's `Key` limit);
  - the name is non-blank and at most 200 characters;
  - the description is non-blank;
  - every query is non-blank and at most 500 characters (it is copied into `DiscoveryRun.Query`);
  - queries are distinct within each entry;
  - **no query appears under two formats** (case-insensitive). A shared query would let one search assign channels to two strata.
- **`Seed_NothingMissing_ReturnsZeroAndWritesNothing`**. Seed list A twice. The second call returns 0, and the row count and every `Id` are unchanged.
- **`Seed_KeyRemovedFromFile_RowKept`**. Seed list A, then seed a list without one of A's keys. The row for the missing key still exists, unchanged.

## Implementation

### 1. Seed DTO and source

`src/PBA.Infrastructure/Services/FormatPredictor/FormatDefinitionSeed.cs`:

```csharp
/// One format entry in format-definitions.json. DeliberatelyPlain is file-only: it records that a
/// format was included as a plain control, and is not persisted (see section 07 decision 5).
public sealed record FormatDefinitionSeed
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required FormatLength ExpectedLength { get; init; }
    public required IReadOnlyList<string> SearchQueries { get; init; }
    public required int AiFeasibility { get; init; }
    public required int WorkPerVideo { get; init; }
    public bool DeliberatelyPlain { get; init; }
}
```

`src/PBA.Infrastructure/Services/FormatPredictor/IFormatDefinitionSource.cs`:

```csharp
/// Supplies the format seed list. Production reads format-definitions.json; tests pass lists.
public interface IFormatDefinitionSource
{
    IReadOnlyList<FormatDefinitionSeed> Load();
}
```

`src/PBA.Infrastructure/Services/FormatPredictor/JsonFormatDefinitionSource.cs`:

- Reads `Path.Combine(AppContext.BaseDirectory, "Data", "Seed", "format-definitions.json")`. Expose the path as a `public const`/`static` value so the tests and the service agree on one path.
- The file's top level is an object with a single `formats` array. Deserialize it into a small private wrapper record, `FormatDefinitionFile(IReadOnlyList<FormatDefinitionSeed> Formats)`.
- Serializer options, built once in a `static readonly` field:
  - `new JsonSerializerOptions(JsonSerializerDefaults.Web)`, which gives camelCase names and case-insensitive matching;
  - `Converters = { new JsonStringEnumConverter() }`;
  - `UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow`, so a misspelt property such as `serachQueries` throws instead of being dropped silently.

  `required` members are enforced by System.Text.Json during deserialization.
- A null result, or a null `formats` array, throws `InvalidOperationException` with the file path in the message. Do not return an empty list: an empty list would look like a successful seed.
- No caching is needed. The source is called once per startup.

### 2. Seed service

`src/PBA.Application/Common/Interfaces/IFormatDefinitionSeedService.cs`:

```csharp
/// <summary>
/// Inserts Format Predictor formats whose Key is missing. Never updates, reactivates or deletes an
/// existing row, so owner edits always stand. Returns the number of rows inserted.
/// </summary>
public interface IFormatDefinitionSeedService
{
    Task<int> SeedAsync(CancellationToken cancellationToken = default);
}
```

`src/PBA.Infrastructure/Services/FormatPredictor/FormatDefinitionSeedService.cs`:

```csharp
public sealed class FormatDefinitionSeedService(
    IAppDbContext db, IFormatDefinitionSource source, TimeProvider timeProvider)
    : IFormatDefinitionSeedService
{
    public Task<int> SeedAsync(CancellationToken cancellationToken = default);
    // 1. existing = keys already in db.FormatDefinitions (one query, into a HashSet<string> with StringComparer.Ordinal)
    // 2. for each seed whose Key is not in existing: Add a FormatDefinition per "Seed semantics" (Proposed, IsActive, CreatedAt from timeProvider)
    // 3. if any were added: one SaveChangesAsync; return the count
}
```

Read `now` once from `timeProvider.GetUtcNow()` before the loop, so every row inserted in one run shares a `CreatedAt`. Copy `SearchQueries` into a new list. Don't alias the DTO's list.

### 3. Seed file

Create `src/PBA.Infrastructure/Data/Seed/format-definitions.json` (the `Data/Seed` folder is new). Shape:

```json
{
  "formats": [
    {
      "key": "public-domain-photo-slideshow",
      "name": "Public-domain photo slideshow with captions",
      "description": "Archive photos shown one after another with short captions and quiet music. No narration.",
      "expectedLength": "Long",
      "searchQueries": ["old photos slideshow", "historical photos with captions"],
      "aiFeasibility": 5,
      "workPerVideo": 1,
      "deliberatelyPlain": true
    }
  ]
}
```

- Omit `deliberatelyPlain` when it is false; the DTO defaults it to `false`.
- Do not include a `ratingStatus` property.

**Rating scales** (proposed, for the owner to confirm):
- `aiFeasibility`: 5 means current AI tools can produce nearly the whole video. 1 means it needs real-world filming or a person's hands on camera.
- `workPerVideo`: 1 means minutes of owner effort per video. 5 means days.

**Every format must be producible by a faceless channel**, because the study is about faceless channels. Write a one- or two-sentence `description` for each entry, saying what the video looks and sounds like and how it differs from its neighbours in the list. Every query must be unique across the whole file, and the test enforces that.

The proposed list has 45 formats. Length: S = `LikelyShort`, L = `Long`, E = `Either`. Plain = `deliberatelyPlain: true`.

| # | key | name | Len | search queries | AI | Work | Plain |
|---|---|---|---|---|---|---|---|
| 1 | `history-documentary` | Narrated history documentary | L | "history documentary narrated"; "untold history explained" | 4 | 4 | |
| 2 | `true-crime-narration` | True crime narration | L | "true crime story narrated"; "unsolved case explained" | 4 | 4 | |
| 3 | `reddit-story-narration` | Reddit story narration over gameplay | E | "reddit stories narrated"; "aita story" | 5 | 1 | |
| 4 | `top-10-listicle` | Top 10 list video | L | "top 10 facts"; "top 10 list ranked" | 5 | 2 | |
| 5 | `motivational-quotes` | Motivational quotes over stock footage | S | "motivational quotes"; "stoic quotes motivation" | 5 | 1 | |
| 6 | `philosophy-explainer` | Philosophy explainer | L | "stoicism explained"; "philosophy explained simply" | 4 | 3 | |
| 7 | `science-explainer-animation` | Animated science explainer | L | "science explained animation"; "how does it work animated" | 3 | 4 | |
| 8 | `space-explainer` | Space and universe explainer | E | "space facts"; "universe explained" | 4 | 3 | |
| 9 | `scary-story-narration` | Scary story narration | L | "scary stories narrated"; "creepypasta narration" | 4 | 3 | |
| 10 | `sleep-story` | Sleep story | L | "sleep story for adults"; "boring history for sleep" | 5 | 2 | |
| 11 | `lofi-ambient-music` | Lo-fi or ambient music mix | L | "lofi beats to study"; "ambient music for focus" | 4 | 1 | |
| 12 | `rain-white-noise` | Rain and white-noise loop | L | "rain sounds for sleeping"; "white noise 10 hours" | 5 | 1 | yes |
| 13 | `silent-screen-recording` | Silent screen recording | L | "screen recording tutorial no talking"; "how to tutorial no voice" | 2 | 2 | yes |
| 14 | `public-domain-photo-slideshow` | Public-domain photo slideshow with captions | L | "old photos slideshow"; "historical photos with captions" | 5 | 1 | yes |
| 15 | `software-tutorial-voiceover` | Software tutorial with voiceover | L | "beginner tutorial step by step"; "excel tutorial for beginners" | 2 | 3 | |
| 16 | `coding-tutorial` | Coding tutorial | L | "coding tutorial for beginners"; "python project tutorial" | 2 | 4 | |
| 17 | `ai-news-roundup` | AI news roundup | E | "ai news this week"; "new ai tools news" | 4 | 3 | |
| 18 | `tech-comparison` | Tech product comparison | L | "which should you buy comparison"; "spec comparison vs" | 3 | 3 | |
| 19 | `stock-market-recap` | Stock market news recap | L | "stock market news today"; "stocks to watch this week" | 4 | 3 | |
| 20 | `personal-finance-explainer` | Personal finance explainer | L | "personal finance explained"; "how to budget money" | 4 | 3 | |
| 21 | `book-summary` | Animated book summary | L | "book summary animated"; "book summary in 10 minutes" | 4 | 3 | |
| 22 | `movie-recap` | Movie recap | L | "movie recap"; "movie explained in minutes" | 3 | 4 | |
| 23 | `gameplay-no-commentary` | Gameplay with no commentary | L | "gameplay no commentary"; "full walkthrough no commentary" | 1 | 2 | yes |
| 24 | `game-tips-guide` | Game tips and guides | E | "beginner tips and tricks game"; "game guide best build" | 2 | 3 | |
| 25 | `minecraft-build-timelapse` | Minecraft build timelapse | E | "minecraft build timelapse"; "minecraft house tutorial" | 1 | 3 | |
| 26 | `oddly-satisfying` | Oddly satisfying clips | S | "oddly satisfying video"; "satisfying asmr shorts" | 2 | 2 | |
| 27 | `hands-only-cooking` | Hands-only cooking recipe | E | "recipe no talking"; "easy recipe asmr cooking" | 1 | 4 | |
| 28 | `hands-only-diy-craft` | Hands-only DIY or craft | E | "diy craft tutorial no talking"; "easy diy ideas hands only" | 1 | 4 | |
| 29 | `drawing-timelapse` | Drawing or painting timelapse | E | "drawing timelapse"; "speed painting" | 1 | 4 | |
| 30 | `ai-art-showcase` | AI art showcase | S | "ai art showcase"; "ai generated images" | 5 | 1 | |
| 31 | `geography-map-explainer` | Map and geography explainer | L | "geography explained map"; "why borders look like this" | 3 | 4 | |
| 32 | `bar-chart-race` | Animated data comparison | E | "bar chart race"; "population comparison animation" | 4 | 2 | |
| 33 | `countdown-timer` | Countdown timer video | L | "10 minute timer"; "countdown timer with alarm" | 5 | 1 | yes |
| 34 | `vocabulary-flashcards` | Vocabulary flashcards | E | "learn spanish words"; "vocabulary practice listening" | 4 | 2 | |
| 35 | `trivia-quiz` | Trivia quiz | E | "trivia quiz questions"; "guess the country quiz" | 5 | 2 | |
| 36 | `riddles-brain-teasers` | Riddles and brain teasers | S | "riddles with answers"; "brain teaser puzzle" | 5 | 1 | |
| 37 | `did-you-know-facts` | Did-you-know fact shorts | S | "did you know facts"; "facts you didn't know" | 5 | 1 | |
| 38 | `guided-meditation` | Guided meditation | L | "guided meditation"; "breathing exercise for anxiety" | 4 | 2 | |
| 39 | `public-domain-audiobook` | Public-domain audiobook reading | L | "public domain audiobook"; "classic audiobook full" | 5 | 1 | yes |
| 40 | `hands-only-unboxing` | Hands-only unboxing | E | "unboxing no talking"; "asmr unboxing" | 1 | 3 | |
| 41 | `city-walking-tour` | City walking tour POV | L | "walking tour 4k"; "city walk pov" | 1 | 3 | |
| 42 | `whiteboard-explainer` | Whiteboard animation explainer | L | "whiteboard animation explained"; "explained with whiteboard drawing" | 3 | 4 | |
| 43 | `stick-figure-animation` | Stick-figure animated comedy | S | "stick figure animation"; "stickman funny animation" | 2 | 4 | |
| 44 | `psychology-facts` | Psychology facts | E | "psychology facts"; "dark psychology tricks" | 5 | 2 | |
| 45 | `mythology-stories` | Mythology stories | L | "greek mythology explained"; "mythology stories narrated" | 4 | 3 | |

Six formats are plain controls (12, 13, 14, 23, 33, 39). The list deliberately leaves out formats that depend on re-uploading other people's copyrighted material (lyric videos, AI covers, podcast clips) and made-for-kids content. Their channel restrictions would confound the sample.

### 4. Copy the file to the output directory

Edit `src/PBA.Infrastructure/PBA.Infrastructure.csproj`. Add the file to the existing `ItemGroup` that holds the blog template's `<Content>` item, or a sibling one:

```xml
<Content Include="Data\Seed\format-definitions.json">
  <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
</Content>
```

**Verify it took effect** (the build passing is not proof):
- `SeedFile_AtLeast40Formats_AllRatingsProposed` passing proves the file reaches the test output directory.
- Run `dotnet publish src/PBA.Api -c Release -o <scratch dir>` and confirm `Data/Seed/format-definitions.json` exists under the publish output. That is the directory the Docker image copies.

### 5. Registration

In `AddFormatPredictorDependencies()` in `src/PBA.Infrastructure/DependencyInjection.cs` (created by section 05):

```csharp
services.AddSingleton<IFormatDefinitionSource, JsonFormatDefinitionSource>();
services.AddScoped<IFormatDefinitionSeedService, FormatDefinitionSeedService>();
```

`TimeProvider` is already registered as a singleton, so don't register it again.

### 6. Startup call

In `src/PBA.Api/Program.cs`, add a second scope block directly after the existing `BrandRankingProfile` seed block, before `app.UseCors()` and well before `app.Run()`:

- Inside the block, resolve `IFormatDefinitionSeedService` and `await SeedAsync()`.
- Log the inserted count at Information when it is greater than 0.
- Catch `Exception` and log a warning through `ILogger<Program>`: "FormatDefinition seed skipped at startup (schema may not be migrated yet, or the seed file is invalid)." Include the exception. This matches the existing block's behaviour on a pre-migration boot.
- Do not gate the block on `FormatPredictor:Enabled`. Formats are own data and must exist before the collector is ever switched on.

Don't add a development-only `/api/format-predictor/seed` endpoint. Startup seeding is enough, and nothing in this slice needs one.

## Files

Create:
```
src/PBA.Infrastructure/Data/Seed/format-definitions.json
src/PBA.Infrastructure/Services/FormatPredictor/FormatDefinitionSeed.cs
src/PBA.Infrastructure/Services/FormatPredictor/IFormatDefinitionSource.cs
src/PBA.Infrastructure/Services/FormatPredictor/JsonFormatDefinitionSource.cs
src/PBA.Infrastructure/Services/FormatPredictor/FormatDefinitionSeedService.cs
src/PBA.Application/Common/Interfaces/IFormatDefinitionSeedService.cs
tests/PBA.Infrastructure.Tests/FormatPredictor/FormatDefinitionSeedTests.cs
```

Modify:
```
src/PBA.Infrastructure/PBA.Infrastructure.csproj      (Content item, CopyToOutputDirectory)
src/PBA.Infrastructure/DependencyInjection.cs         (two registrations in AddFormatPredictorDependencies)
src/PBA.Api/Program.cs                                (startup seed block after the BrandRankingProfile block)
```

## Done when

- All six tests above pass. `dotnet build PBA.slnx` succeeds with warnings as errors, and `dotnet test PBA.slnx` is green.
- The publish output contains `Data/Seed/format-definitions.json`.
- Starting the API against a migrated local database inserts 45 `FormatDefinitions` rows. Every row is `Proposed` and active, and a restart inserts 0.
- The 45 ratings are still marked proposed, for the owner to confirm at the slice 2 review stop (Q6).
