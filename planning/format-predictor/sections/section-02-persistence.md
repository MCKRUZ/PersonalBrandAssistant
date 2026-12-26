# Section 02: Persistence

## What this section delivers

This section stores the nine FormatPredictor entities from section 01 in Postgres through EF Core. It covers:

- one EF configuration per entity, with indexes, check constraints and per-relationship delete rules;
- the `DbSet`s on `ApplicationDbContext` and `IAppDbContext`;
- a registration of `IDbContextFactory<ApplicationDbContext>` (used only by the quota guard in section 05);
- the `AddFormatPredictor` migration;
- the generated idempotent production SQL script.

The persistence tests run on real Postgres through Testcontainers. They cover the migration, the constraints and the cascades.

**Depends on:** section 01 (domain model). It provides the entity classes in `src/PBA.Domain/Entities/FormatPredictor/`, the enums in `src/PBA.Domain/Enums/` and the `EnrolmentReasonResult` record.

**Blocks:** section 05 (quota guard, which needs the factory and the `QuotaLedgerEntries` table) and section 06 (retention sweeper, which needs the tables, the database-level cascades and the timestamp indexes). Section 07 (format seed) also writes `FormatDefinitions`.

**Can run in parallel with:** section 03 (options) and section 04 (data seam and fixtures). Neither touches the files listed here.

## Background

The Format Predictor follows a sample of new YouTube channels. YouTube's data rules require other channels' data to expire on a schedule. So the data is split into tables by **retention class**, and retention only ever deletes whole rows. Section 06 builds the sweeper. This section must give it the right schema:

- **Key rows hold only IDs and our own derived facts.** `CohortChannel` is the key row. Metadata (`CohortChannelMetadata`) and statistics (`CohortChannelSnapshot`) are separate child tables, each on its own clock. Deleting the key row must take all its children with it. The sweeper uses `ExecuteDeleteAsync`, which bypasses EF's change tracker. So the cascades **must exist at the database level** (`ON DELETE CASCADE`), not only in EF.
- **A format must never delete a cohort.** `FormatDefinition` is the stratum that channels are sampled under. Deleting a format must be refused, never cascaded.
- **Every API-derived row carries `Source`.** The `DataSource` enum is `Unknown` (0, treated as live), `Fixture` and `YouTubeApi`. Synthetic test data uses IDs that start with `FIXTURE_`. A database check constraint makes it impossible to store a row marked `Fixture` with a real-looking channel ID, so fixture data can't be confused with collected data.
- **Public repository.** No keys and no collected data go into git. The migration and the SQL script contain schema only.

Retention classes, for context on which timestamps get indexed:

| Class | Tables | Timestamp the clock runs on |
| --- | --- | --- |
| `Own` | `FormatDefinition`, `QuotaLedgerEntry`, `RetentionRun` | `CreatedAt`, `At`, `StartedAt` |
| `Derived` | `CohortChannel` (key row), `EnrolmentDecision`, `DiscoveryRun`, `DiscoveryHit` | `FirstFoundAt`, `DecidedAt`, `RanAt`, `FoundAt` |
| `Metadata` | `CohortChannelMetadata` | `RefreshedAt` |
| `Statistics` | `CohortChannelSnapshot` | `CapturedAt`. Once approved, the sweeper also checks the parent's `LastConfirmedAt` |

Section 06's `RetentionRegistry` owns the mapping itself. This section only indexes those columns.

### Entity shapes (from section 01, repeated so this section stands alone)

The entities have fields only and no navigation properties. Ids are `Guid`. YouTube IDs are strings of at most 64 characters. Times are UTC `DateTimeOffset`.

```csharp
class FormatDefinition { Guid Id; string Key; string Name; string Description; FormatLength ExpectedLength;
    IReadOnlyList<string> SearchQueries /* jsonb */; int AiFeasibility; int WorkPerVideo;
    RatingStatus RatingStatus; bool IsActive; DateTimeOffset CreatedAt; }
class DiscoveryRun { Guid Id; Guid FormatDefinitionId; string Query; DateTimeOffset PublishedAfter;
    DateTimeOffset RanAt; int ResultCount; DataSource Source; }
class DiscoveryHit { Guid Id; Guid DiscoveryRunId; int Rank; string VideoId; string ChannelId;
    DateTimeOffset FoundAt; DataSource Source; }
class CohortChannel { Guid Id; string ChannelId; Guid StratumFormatId; CohortStatus Status;
    DateTimeOffset FirstFoundAt; DateTimeOffset? EnrolledAt; int? AgeAtEnrolmentDays; bool ReusedAccount;
    int EvaluationCount; DateTimeOffset? NextEvaluationAt; DateTimeOffset? LastConfirmedAt; DataSource Source; }
class EnrolmentDecision { Guid Id; Guid CohortChannelId; DateTimeOffset DecidedAt; EnrolmentOutcome Outcome;
    IReadOnlyList<EnrolmentReasonResult> Reasons /* jsonb */; string RulesVersion; DataSource Source; }
class CohortChannelMetadata { Guid CohortChannelId /* PK + FK */; DateTimeOffset AccountCreatedAt;
    string UploadsPlaylistId; DateTimeOffset RefreshedAt; DataSource Source; }
class CohortChannelSnapshot { Guid Id; Guid CohortChannelId; DateOnly CapturedOn; long? Subscribers;
    long VideoCount; DateTimeOffset CapturedAt; DataSource Source; }
class QuotaLedgerEntry { Guid Id; DateOnly QuotaDay; QuotaBucket Bucket; string Method; int Units;
    DataSource Source; QuotaCallOutcome Outcome; DateTimeOffset At; }
class RetentionRun { Guid Id; DateTimeOffset StartedAt; DateTimeOffset? CompletedAt; bool ApprovedAtRun;
    bool ApprovalDependentDeletesSkipped; IReadOnlyDictionary<string, int> DeletedByTable /* jsonb */;
    IReadOnlyList<string> FailedTables /* jsonb */; }
```

`EnrolmentReasonResult` is `record (EnrolmentRule Rule, RuleResult Result)`.

## Tests first

All tests in this section run on **Testcontainers Postgres** (`pgvector/pgvector:pg16`), migrated with the real migration. The InMemory provider ignores check constraints, unique indexes and database cascades, so it can't prove any of these. Docker must be running. Like the existing persistence tests, these **fail rather than skip** when Docker is missing.

Conventions: xUnit 2.9.3, names in `Method_Scenario_Result` form, Arrange-Act-Assert.

### Fixture

Reuse the existing `ChannelAnalyticsDbFixture` from `tests/PBA.Infrastructure.Tests/Data/ChannelAnalyticsPersistenceTests.cs` through `IClassFixture<ChannelAnalyticsDbFixture>`. It is not analytics-specific:

- it starts `pgvector/pgvector:pg16`;
- it builds an `NpgsqlDataSource` with `EnableDynamicJson()` and `UseVector()`;
- it runs `MigrateAsync()` on the full schema;
- it exposes `CreateContext()`.

Don't copy it or rename it.

Tests in one class share a database. Make every row unique per test, so tests never depend on each other's rows:

- channel IDs: `FIXTURE_` plus a `Guid` suffix;
- format `Key`s: a `Guid` suffix.

Every `DateTimeOffset` written must have a **zero offset** (`new DateTimeOffset(..., TimeSpan.Zero)`), because Npgsql rejects non-UTC offsets for `timestamptz`. Tests never read the wall clock.

### `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorPersistenceTests.cs`

- **`CheckConstraint_FixtureSourceWithRealLookingId_Rejected`**
  - Insert a `CohortChannel` with `Source = Fixture` and `ChannelId = "UCabc..."`. The save throws a `DbUpdateException` whose inner exception is a `PostgresException` with `SqlState == "23514"` (check violation).
  - With a fresh context, the same row with `ChannelId = "FIXTURE_abc..."` saves.
  - Also assert that `"FIXTUREXabc"` is rejected. This proves the `_` in the prefix is matched literally, not as a `LIKE` wildcard (see the constraint expression below).
  - A row with `Source = YouTubeApi` and a real-looking ID saves.
  - Repeat the same cases for `DiscoveryHit`, which needs a parent `DiscoveryRun` and `FormatDefinition`.
- **`UniqueIndex_SnapshotPerChannelPerDay_RejectsDuplicate`**
  - Two `CohortChannelSnapshot`s for one channel on the same `CapturedOn`: the second save throws (`SqlState == "23505"`).
  - A snapshot for the same channel on the next day saves.
- **`DeleteChannel_CascadesToMetadataSnapshotsDecisions`**
  - Seed two channels, each with metadata, two snapshots and two decisions.
  - Delete one channel with `ExecuteDeleteAsync`, because the sweeper deletes that way and it proves the cascade is in the database, not EF's change tracker.
  - Its metadata, snapshots and decisions are gone. The other channel's rows all remain.
- **`DeleteRun_CascadesToHits`**
  - Same shape for `DiscoveryRun` and its `DiscoveryHit`s, deleted with `ExecuteDeleteAsync`.
  - This test isn't in the plan's list. It covers the second cascade relationship, which section 06 relies on.
- **`DeleteFormatDefinition_WithCohortChannels_Restricted`**
  - Seed a format, a `CohortChannel` whose `StratumFormatId` points at it, and a `DiscoveryRun` for it.
  - Deleting the format throws a foreign-key violation (`SqlState == "23503"`). Assert it both through `ExecuteDeleteAsync` and through `Remove` plus `SaveChangesAsync`.
  - Afterwards, the format, channel and run all still exist.
- **`JsonbColumns_RoundTrip`**
  - Write non-empty values: `FormatDefinition.SearchQueries` (three strings), `EnrolmentDecision.Reasons` (several `EnrolmentReasonResult`s with mixed rule results), `RetentionRun.DeletedByTable` (several entries) and `RetentionRun.FailedTables` (two names).
  - Read them back through a **fresh** context. Each equals what was written: sequence-equal for the lists, the same key/value set for the dictionary.
  - Also round-trip the empty list and empty dictionary, which are the normal state of a clean `RetentionRun`.

### `tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorMigrationTests.cs`

This class uses its **own container** and no class fixture, because it migrates down and would corrupt a shared schema. Copy the shape of `ChannelAnalyticsMigrationTests` in `ChannelAnalyticsPersistenceTests.cs`: `to_regclass` checks through a raw `NpgsqlConnection`, and `db.GetService<IMigrator>().MigrateAsync(PreviousMigration)` to go down.

- **`Migration_AppliesAndRollsBack`**
  - `ThisMigration` is the generated `<timestamp>_AddFormatPredictor`. `PreviousMigration` is `20260826143532_WidenChannelSnapshotVideoTitle`, the newest existing migration when this was written. Check that nothing newer has landed before generating.
  - Migrate fully, then assert all nine tables exist: `FormatDefinitions`, `DiscoveryRuns`, `DiscoveryHits`, `CohortChannels`, `EnrolmentDecisions`, `CohortChannelMetadata`, `CohortChannelSnapshots`, `QuotaLedgerEntries`, `RetentionRuns`.
  - Assert the two check constraints exist (`SELECT EXISTS(SELECT 1 FROM pg_constraint WHERE conname = '...')`).
  - Migrate down to `PreviousMigration`. All nine tables are gone, and earlier tables (for example `ChannelMetricSnapshots` and `Contents`) are intact.

### `tests/PBA.Infrastructure.Tests/FormatPredictor/DbContextFactoryRegistrationTests.cs`

The factory registration is new DI wiring with a known lifetime trap (see Implementation, step 4). It gets its own test.

- **`AddInfrastructureDependencies_FactoryAndScopedContext_BothResolveUnderScopeValidation`**
  - Build a `ServiceCollection` and call `AddInfrastructureDependencies` with an in-memory `IConfiguration` holding a dummy `ConnectionStrings:DefaultConnection`. Nothing connects.
  - Build it with `new ServiceProviderOptions { ValidateScopes = true }`.
  - Resolve `IDbContextFactory<ApplicationDbContext>` from the **root** provider and call `CreateDbContext()`.
  - Resolve `ApplicationDbContext` and `IAppDbContext` from a scope.
  - All three succeed.
  - The factory-made context and the scoped context are **different instances**, and both use the Npgsql provider (`db.Database.IsNpgsql()`).
  - Don't use `ValidateOnBuild`. It would validate unrelated registrations that need other configuration.

## Implementation

### 1. Entity configurations

Create one `IEntityTypeConfiguration<T>` per entity in **`src/PBA.Infrastructure/Data/Configurations/FormatPredictor/`**, in namespace `PBA.Infrastructure.Data.Configurations.FormatPredictor`. `ApplicationDbContext.OnModelCreating` already calls `modelBuilder.ApplyConfigurationsFromAssembly(...)`, which picks up the subfolder. Nothing else needs registering.

Files:

```
FormatDefinitionConfiguration.cs
DiscoveryRunConfiguration.cs
DiscoveryHitConfiguration.cs
CohortChannelConfiguration.cs
EnrolmentDecisionConfiguration.cs
CohortChannelMetadataConfiguration.cs
CohortChannelSnapshotConfiguration.cs
QuotaLedgerEntryConfiguration.cs
RetentionRunConfiguration.cs
JsonbConversion.cs            (shared jsonb helper, see below)
FixtureIdConstraint.cs        (shared check-constraint SQL, see below)
```

Follow `src/PBA.Infrastructure/Data/Configurations/ChannelMetricSnapshotConfiguration.cs`. Repo conventions:

- every enum uses `.HasConversion<int>()`;
- names are EF defaults: PascalCase plural tables named after the `DbSet` property, PascalCase columns, `IX_Table_Cols` indexes;
- `DateOnly` maps to Postgres `date` natively;
- strings get `HasMaxLength` except deliberate free text, which is left unbounded.

**String lengths:**

| Property | Max length |
| --- | --- |
| `CohortChannel.ChannelId`, `DiscoveryHit.ChannelId`, `DiscoveryHit.VideoId`, `CohortChannelMetadata.UploadsPlaylistId` | 64 (YouTube IDs) |
| `FormatDefinition.Key` | 100 |
| `FormatDefinition.Name` | 200 |
| `DiscoveryRun.Query` | 500 |
| `QuotaLedgerEntry.Method` | 100 |
| `EnrolmentDecision.RulesVersion` | 32 |
| `FormatDefinition.Description` | Unbounded (free text). The repo's own note in `ChannelMetricSnapshotConfiguration` explains why caps on free text are pure downside in Postgres |

All strings are required.

**Keys:**

- `Id` is the key on every entity except `CohortChannelMetadata`.
- `CohortChannelMetadata`'s key **is** `CohortChannelId` (one-to-one with its channel).

**jsonb columns.** These four go through a `ValueConverter` to a JSON string plus a `ValueComparer`, stored with `.HasColumnType("jsonb")` and `.IsRequired()`:

- `FormatDefinition.SearchQueries`
- `EnrolmentDecision.Reasons`
- `RetentionRun.DeletedByTable`
- `RetentionRun.FailedTables`

The InMemory provider can't map these types directly, and sections 05 to 09 use InMemory for service tests. So the converter is required, not optional; this is the same reasoning as `ChannelMetricSnapshotConfiguration` lines 31 to 51.

Four columns need the same converter and comparer, so put them in one helper, `JsonbConversion.cs`:

```csharp
internal static class JsonbConversion
{
    /// Stores TProperty as jsonb via a JSON-string converter; deserializes into TConcrete.
    /// Comparer compares by serialized form (same approach as ChannelMetricSnapshotConfiguration).
    public static PropertyBuilder<TProperty> HasJsonbConversion<TProperty, TConcrete>(
        this PropertyBuilder<TProperty> property) where TConcrete : TProperty, new();
}
```

Usage example: `builder.Property(r => r.FailedTables).HasJsonbConversion<IReadOnlyList<string>, List<string>>();`

- Use default `JsonSerializerOptions` (`(JsonSerializerOptions?)null`) for both directions. The converter is the only read/write path, so this is self-consistent.
- A null deserialization result becomes `new TConcrete()`.
- `EnrolmentReasonResult` is a positional record. System.Text.Json round-trips it through its constructor, with enums as integers, which is what `JsonbColumns_RoundTrip` proves.

**Relationships and delete behaviour.** No navigation properties exist, so configure each one from the dependent with `HasOne<TPrincipal>().WithMany()` (or `.WithOne()`) and `.HasForeignKey(...)`:

| Dependent | Principal | Delete behaviour |
| --- | --- | --- |
| `DiscoveryRun.FormatDefinitionId` | `FormatDefinition` | `Restrict` |
| `CohortChannel.StratumFormatId` | `FormatDefinition` | `Restrict`: deleting a format must never delete a cohort |
| `DiscoveryHit.DiscoveryRunId` | `DiscoveryRun` | `Cascade` |
| `EnrolmentDecision.CohortChannelId` | `CohortChannel` | `Cascade` |
| `CohortChannelMetadata.CohortChannelId` (PK and FK) | `CohortChannel` | `Cascade`, one-to-one: `HasOne<CohortChannel>().WithOne().HasForeignKey<CohortChannelMetadata>(m => m.CohortChannelId)` |
| `CohortChannelSnapshot.CohortChannelId` | `CohortChannel` | `Cascade` |

Check the generated migration afterwards. Each cascade must say `onDelete: ReferentialAction.Cascade` and each restrict `ReferentialAction.Restrict`, because the sweeper's `ExecuteDeleteAsync` depends on the database doing the cascade.

**Unique indexes:**

- `FormatDefinition.Key`
- `CohortChannel.ChannelId`
- `CohortChannelSnapshot (CohortChannelId, CapturedOn)`. This also serves as the FK index, so no separate one is needed.

**Non-unique indexes:**

- On each retention timestamp:
  - `FormatDefinition.CreatedAt`
  - `QuotaLedgerEntry.At`
  - `RetentionRun.StartedAt`
  - `CohortChannel.FirstFoundAt`
  - `CohortChannel.LastConfirmedAt` (used by the approved-statistics rule)
  - `EnrolmentDecision.DecidedAt`
  - `DiscoveryRun.RanAt`
  - `DiscoveryHit.FoundAt`
  - `CohortChannelMetadata.RefreshedAt`
  - `CohortChannelSnapshot.CapturedAt`
- On `Source`, for every table that has it: `DiscoveryRun`, `DiscoveryHit`, `CohortChannel`, `EnrolmentDecision`, `CohortChannelMetadata`, `CohortChannelSnapshot`, `QuotaLedgerEntry`.
- On `QuotaLedgerEntry (QuotaDay, Bucket, Source)`, the guard's spend query in section 05.
- EF adds indexes on the remaining FK columns by convention. Don't add them by hand.

**Fixture-ID check constraints.** Every table with a channel ID gets one: `CohortChannel` and `DiscoveryHit`. Put the SQL builder in `FixtureIdConstraint.cs` so both use the same expression:

```csharp
internal static class FixtureIdConstraint
{
    /// SQL: "Source" <> <(int)DataSource.Fixture> OR left("<column>", 8) = 'FIXTURE_'
    public static string Sql(string column);
}
```

Apply it with `builder.ToTable(t => t.HasCheckConstraint("CK_CohortChannels_FixtureIdPrefix", FixtureIdConstraint.Sql("ChannelId")))`, and do the same for `CK_DiscoveryHits_FixtureIdPrefix`.

Two deliberate choices:

1. The plan writes the rule as `ChannelId LIKE 'FIXTURE_%'`. In `LIKE`, `_` is a single-character wildcard, so that would accept `FIXTUREX...`. `left(..., 8) = 'FIXTURE_'` checks the prefix literally, which is what the rule means. The test asserts the `FIXTUREX` case.
2. The `Fixture` value comes from `(int)DataSource.Fixture`, never a literal number. Renumbering the enum then changes the constraint visibly in the next migration diff.

These are the first check constraints in the repo.

### 2. `DbSet`s

In `src/PBA.Infrastructure/Data/ApplicationDbContext.cs`, add these in the existing `=> Set<T>()` style:

```
FormatDefinitions, DiscoveryRuns, DiscoveryHits, CohortChannels, EnrolmentDecisions,
CohortChannelMetadata, CohortChannelSnapshots, QuotaLedgerEntries, RetentionRuns
```

Add a `using PBA.Domain.Entities.FormatPredictor;`. `CohortChannelMetadata` stays singular, like the existing `HeldMedia`, so the table name reads naturally.

Add the same nine `DbSet<T> X { get; }` members to `src/PBA.Application/Common/Interfaces/IAppDbContext.cs`.

### 3. Migration

Generate it with the repo's `dotnet-ef` (10.0.5). The design-time path uses `DesignTimeDbContextFactory` (`Host=localhost;Database=pba_design_time`), so no database needs to be running:

```
dotnet ef migrations add AddFormatPredictor --project src/PBA.Infrastructure --startup-project src/PBA.Api --output-dir Data/Migrations
```

This produces `src/PBA.Infrastructure/Data/Migrations/<yyyyMMddHHmmss>_AddFormatPredictor.cs`, its `.Designer.cs`, and an updated `ApplicationDbContextModelSnapshot.cs`.

Read the generated `Up`. It must contain **only** the nine new tables, their indexes, FKs and two check constraints. Any change to an existing table means the model snapshot had drifted. Stop and find out why before going on; don't ship unrelated schema changes inside this migration. `Down` must drop exactly the nine tables.

### 4. `IDbContextFactory<ApplicationDbContext>` registration

The quota guard (section 05) is a singleton that writes its ledger through its **own** short-lived context, committed straight away, so it can never flush or lose a caller's work. It needs `IDbContextFactory<ApplicationDbContext>` with exactly the same options as the scoped context.

Register it in `src/PBA.Infrastructure/DependencyInjection.cs`, inside `AddInfrastructureDependencies`, **right next to** the existing `AddDbContext` call. The local `dataSource` (built with `EnableDynamicJson()` and `UseVector()`) only exists there. Section 05's `AddFormatPredictorDependencies` doesn't register the factory again.

- Pull the existing options lambda into one local `Action<DbContextOptionsBuilder>`: `UseNpgsql(dataSource, npgsql => npgsql.UseVector().MigrationsAssembly(...))`. Pass that same delegate to both registrations, so the two contexts can't drift apart.
- **Lifetime trap (moderate confidence; the test above is the proof).** `AddDbContext` registers `DbContextOptions<ApplicationDbContext>` as **scoped** by default. `AddDbContextFactory` registers a **singleton** factory and only `TryAdd`s the options. If it runs second, the singleton factory ends up depending on scoped options. Resolving it then throws under scope validation, which is on by default in the Development environment.
  - Fix: keep `AddDbContext` (the context stays scoped and is otherwise unchanged) and pass `optionsLifetime: ServiceLifetime.Singleton`. Then call `AddDbContextFactory<ApplicationDbContext>(sameDelegate)`.
  - Making the options singleton is safe: `DbContextOptions` are immutable and built over the singleton `NpgsqlDataSource`.
  - Check this against the EF Core 10 docs while implementing. If EF has changed how these two calls interact, follow the docs, and keep `AddInfrastructureDependencies_FactoryAndScopedContext_BothResolveUnderScopeValidation` as the gate.
- `IAppDbContext` stays registered as it is now (scoped, forwarding to `ApplicationDbContext`).

### 5. Production SQL script

The app never migrates its schema at startup. Production schema changes go out as SQL in `scripts/migrate-add-*.sql`. Generate this one:

```
dotnet ef migrations script 20260826143532_WidenChannelSnapshotVideoTitle AddFormatPredictor --idempotent --project src/PBA.Infrastructure --startup-project src/PBA.Api --output scripts/migrate-add-format-predictor.sql
```

Add a short hand-written SQL comment header at the top. It should say:

- what the script adds: nine FormatPredictor tables, schema only, no data;
- that it is idempotent, guarded per migration ID in `__EFMigrationsHistory`;
- that it covers only `AddFormatPredictor`. Production has no scripts yet for the two migrations before it (`AddHeldMedia`, `WidenChannelSnapshotVideoTitle`), so whoever applies this must first confirm those are in production's `__EFMigrationsHistory`;
- that it is **not applied to the Mac Mini without the owner's go-ahead**.

Don't apply it anywhere.

## Files touched

```
src/PBA.Infrastructure/Data/Configurations/FormatPredictor/   9 configurations + JsonbConversion.cs + FixtureIdConstraint.cs   (new)
src/PBA.Infrastructure/Data/ApplicationDbContext.cs                                             (+9 DbSets)
src/PBA.Application/Common/Interfaces/IAppDbContext.cs                                          (+9 DbSets)
src/PBA.Infrastructure/DependencyInjection.cs                  shared options delegate, optionsLifetime, AddDbContextFactory
src/PBA.Infrastructure/Data/Migrations/<ts>_AddFormatPredictor.cs (+ .Designer.cs, updated ApplicationDbContextModelSnapshot.cs)
scripts/migrate-add-format-predictor.sql                       (new, generated + header)
tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorPersistenceTests.cs   (new)
tests/PBA.Infrastructure.Tests/FormatPredictor/FormatPredictorMigrationTests.cs     (new)
tests/PBA.Infrastructure.Tests/FormatPredictor/DbContextFactoryRegistrationTests.cs (new)
```

## Done when

- `dotnet build PBA.slnx` passes with warnings as errors.
- The tests above pass with Docker running, and the existing persistence and cutover tests still pass. `CutoverTests` runs `MigrateAsync`, which now includes this migration.
- The generated migration contains only FormatPredictor schema.
- `scripts/migrate-add-format-predictor.sql` exists with its header and has not been applied anywhere.
