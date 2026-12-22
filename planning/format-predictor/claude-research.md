# Format Predictor: research findings

The policy and quota research is in `policy-notes.md`; read that first. This file covers the codebase. Everything here was read on 2026-12-22 from branch `v2-rebuild` at `b5e2b98`.

## 1. Where the handoff and the code disagree

| # | Handoff says | Code / docs say | Effect on plan |
| --- | --- | --- | --- |
| 1 | `v2-rebuild` is newer than `main`; they differ in 3 files under `src/` | **Confirmed.** `v2-rebuild` b5e2b98 (2026-11-24) vs `main` 5af962b (2026-08-26). The files: `PBA.Api/Dockerfile`, `PBA.Infrastructure/DependencyInjection.cs`, `PBA.Infrastructure.csproj` | Branch from `v2-rebuild` |
| 2 | Active projects are Domain, Application, Infrastructure, Api and their tests | `PBA.slnx` also contains `tools/PBA.Migration` and `tests/PBA.Migration.Tests` (a v1-to-v2 data migrator). There is **no** `PBA.Domain.Tests`: domain types are tested from Application and Infrastructure tests | New domain logic gets its tests in `PBA.Application.Tests` |
| 3 | `CLAUDE.md` is out of date | **Confirmed.** Its Stack section still says the database is TBD | Not fixed in this plan (out of scope); flagged |
| 4 | Uploads share the 10,000-unit quota; reserve room for them | **Out of date.** Since 2026-06-01, `videos.insert` has its own bucket. The comments in `YouTubeUploadPacer.cs`, `YouTubeConnector.cs` and `YouTubePublishingOptions.cs` still say 1,600 of the 10,000 units | Predictor's shared-bucket ceiling only needs to leave room for the smaller publishing and analytics calls. Pacer not touched |
| 5 | Add a `QuotaLedger` table | `YouTubeUploadPacer` deliberately keeps **no** spend ledger. Its comment calls one "a second source of truth that drifts", and it counts bookings instead | The ledger is scoped to the predictor's own calls only, which have no bookings to count from. Google's `quotaExceeded` overrides it |
| 6 | `YouTubeApiClient` is OAuth-only with `Mine = true`; its records lack publish date and duration | **Confirmed.** It is also marked "untested by design" | New, separate public client. The existing one stays untouched |
| 7 | Copy the poller's failure handling | **Confirmed** (`ChannelMetricPollingService.cs:78-92`, the completion row is written last at lines 183-193). But the poller reads `DateTimeOffset.Now`, not `TimeProvider` | Copy the failure handling; new jobs take `TimeProvider` |
| 8 | (not mentioned) | **The app never migrates its schema at startup.** Production schema changes are hand-written SQL in `scripts/migrate-add-*.sql`. There are none for the two newest migrations (`AddHeldMedia`, `WidenChannelSnapshotVideoTitle`) | Slice 1 ships an EF migration **and** a matching `scripts/migrate-add-format-predictor.sql`. Neither is applied to prod without a go-ahead |
| 9 | (not mentioned) | `YouTubeOAuthOptions` (`Publishing:YouTube`) already has an `ApiKey` key that nothing reads. Prod compose sets it | The public client reads that same key: same Google project, so III.D.1 is satisfied. The owner must confirm it is a key from that project |
| 10 | (not mentioned) | Option classes are never validated (no `ValidateOnStart` anywhere) | The new options validate on start: a bad retention value must fail loudly, never silently keep data too long |
| 11 | (not mentioned) | Docker-based integration tests don't skip when Docker is missing; they fail | Retention tests that need real Postgres follow the same rule; the gate tests use InMemory |
| 12 | (not mentioned) | API endpoints have no sign-in; the app is reachable only on the private network | Matters for the audit's reviewer-access clause; noted in the application |

## 2. Conventions to follow

**EF Core**
- Add each new `DbSet` to both `ApplicationDbContext` (`public DbSet<X> Xs => Set<X>();`) and `IAppDbContext`.
- One `IEntityTypeConfiguration<T>` per entity under `src/PBA.Infrastructure/Data/Configurations/`, picked up by `ApplyConfigurationsFromAssembly`.
- Names are EF defaults: PascalCase plural tables, PascalCase columns, indexes named `IX_Table_Cols`.
- Enums are stored as `int` via `HasConversion<int>()`.
- Strings get `HasMaxLength`, except deliberate free text.
- Dictionaries and lists become `jsonb` through a `ValueConverter` plus `ValueComparer`. The InMemory provider needs this; see `ChannelMetricSnapshotConfiguration.cs:35-51`.
- Unique indexes use non-null sentinels where the poller upserts (Postgres treats NULLs as distinct).
- Migrations are generated with the local `dotnet-ef` 10.0.5 against `DesignTimeDbContextFactory`, named `yyyyMMddHHmmss_Name`.

**Options**
- `public sealed class XOptions` with `public const string SectionName`, `{ get; init; }` properties with defaults, and gates defaulting to `false`.
- Bound with `services.Configure<T>(configuration.GetSection(T.SectionName))`. Defaults go in `src/PBA.Api/appsettings.json`; secrets arrive as `Section__Key` environment variables from compose.
- Read gates through `IOptionsMonitor<T>.CurrentValue` on every pass (the poller's style) so a flag change takes effect without a restart. `IdeaScoringService` captures `IOptions.Value` once and needs a restart; don't copy that.

**Background services**
- Shape: `BackgroundService` with a `while` loop, `try/catch (ex) when ex is not OperationCanceledException`, a log line, then `Task.Delay`. The real work sits in an `internal` method that tests call directly with a fixed time.
- Resolve `ApplicationDbContext` from a fresh scope per run.
- Isolate each item: on failure, `db.ChangeTracker.Clear()` and continue.
- Register with `AddHostedService` in `PBA.Infrastructure/DependencyInjection.cs`.
- `TimeProvider.System` is registered once, at `DependencyInjection.cs:220`, inside the publishing block. It is already a singleton, so new jobs can take it without re-registering.
- The YouTube quota day starts at midnight Pacific. `YouTubeUploadPacer` reads it as a fixed UTC-8 so the day rolls late, never early. The ledger reuses that rule.

**HTTP and SDK clients**
- Google APIs go through the Google .NET SDK behind a thin interface returning plain records (`IYouTubeApiClient`). Typed `HttpClient`s with `AddStandardResilienceHandler` and retries off are the pattern for raw HTTP (`DependencyInjection.cs:290-356`).
- Keyed services resolve through a factory so they get their configured client (`DependencyInjection.cs:189-215`, see the comment at 201-205).

**Tests**
- Infrastructure tests: xUnit, Moq, EF InMemory (`UseInMemoryDatabase(Guid)`), a `Harness`/`Build` helper with a real `ServiceCollection`, a mocked `IServiceScopeFactory`, and a mocked `IOptionsMonitor`. See `ChannelMetricPollingServiceTests.cs`.
- Failure injection: `DbContext` subclasses that throw on a chosen write (`FailOnAccountWriteDbContext`, `RejectLongTitleDbContext`).
- Gate test model: `CutoverTests.ScoringSweep_InvokesLlm_OnlyWhenScoringGateEnabled` (`[Theory]` over the flag).
- Real Postgres: `ChannelAnalyticsDbFixture` (`pgvector/pgvector:pg16`, `MigrateAsync`, `IClassFixture`). Use it where InMemory can't prove the behaviour: bulk `ExecuteDeleteAsync`, unique indexes, cascade deletes.
- Test clock: `tests/PBA.Infrastructure.Tests/Publishing/FixedClock.cs` (overrides `GetUtcNow`). It needs a settable variant to cross day boundaries in a test.
- Naming: `Method_Scenario_Result`.

**Angular** (needed in slice 5, not 0–2)
- The analytics page is one component with PrimeNG tabs (`features/analytics/analytics.component.ts`), routed at `app.routes.ts:15`, with a sidebar entry at `shell/sidebar/sidebar.component.ts:157`. Results will be a new route, not a sixth tab, because the page asks different questions from channel analytics.

## 3. Testing context summary

- Backend: `dotnet test PBA.slnx`. Warnings are errors (`Directory.Build.props`).
- Docker is needed for the Postgres-backed tests.
- Coverage target: 80% on new code (`coverlet.collector` is already referenced).
