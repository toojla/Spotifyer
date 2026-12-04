# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

Spotifyer is a small distributed .NET app that tracks Spotify listening and answers questions about artists ("new artists this year", "top artists by plays/minutes"). A thin CLI talks HTTP to an Azure Functions app, which is the only writer to Azure Table Storage (Azurite locally). See `README.md` for the user-facing run/usage docs — this file covers the parts you only learn by reading multiple files together.

## Commands

```powershell
dotnet build                              # build the whole solution (Spotifyer.slnx)
dotnet test                               # all tests
dotnet test --filter "FullyQualifiedName~FullScenario_AgainstAzurite"   # a single test
dotnet run --project src/Spotifyer.AppHost          # Aspire: starts Azurite + Functions + dashboard
func start --script-root src/Spotifyer.Functions    # Functions host alone (needs Azurite on :10002 for Tables)
dotnet run --project src/Spotifyer.Cli -- <command> # CLI (status | sync | import | new-artists | top | login)
az deployment sub create --location swedencentral --template-file iac/main.bicep --parameters iac/main.bicepparam   # deploy to Azure (add --what-if to dry-run)
```

- **Solution is `Spotifyer.slnx`** (new XML solution format), not a `.sln`.
- **Central Package Management**: every version lives in `Directory.Packages.props`; individual `.csproj` files use versionless `<PackageReference>`. Add or bump a dependency there, not in the csproj.
- All projects target **net10.0**.
- The integration test (`TableStorageIntegrationTests`) talks to **real Azurite** and **auto-skips** if it can't connect to `UseDevelopmentStorage=true`. Start Azurite (Docker, see README) to actually run it. Unit tests use in-memory store fakes (one per store, bundled by `InMemoryStores.cs`) and need nothing.

## Architecture

Dependency direction: `Cli → Core`, `Functions → {Core, Storage, ServiceDefaults}`, `Storage → Core`. **Core depends on nothing in the solution** and is storage-agnostic.

- **`Spotifyer.Core`** — domain models, store *interfaces* (`Abstractions/`, one interface per file), the dedup/normalization logic (`Domain/Keys.cs`), the Spotify gateway + sync algorithm, the GDPR parser, and the shared write path (`Ingest/PlayIngestor.cs`). HTTP contract DTOs live here too (`Contracts/ApiContracts.cs`) so CLI and Functions can't drift.
- **`Spotifyer.Storage`** — Azure Table Storage implementations of the Core interfaces. `StorageRegistration.AddSpotifyerStorage()` wires them up; `EnsureTablesAsync` creates tables at startup.
- **`Spotifyer.Functions`** — .NET 10 isolated worker. Timer-triggered sync + HTTP endpoints. Composes Core + Storage; this is the process that owns all writes.
- **`Spotifyer.Cli`** — `System.CommandLine` thin client. References Core only (for the GDPR parser, the PKCE login flow, and the contract DTOs). **It never touches storage** — every read/write goes over HTTP. `Program.cs` is just the composition root; the whole command tree + handlers live in `CommandFactory.CreateRootCommand()`. The Function base URL resolves as `--api-url` flag > `$SPOTIFYER_API_URL` > saved config (`CliConfig`, at `%APPDATA%\Spotifyer\config.json`) > `http://localhost:7071`; the function key (`x-functions-key`) as `$SPOTIFYER_API_KEY` > saved config. Packaged as a .NET global tool (`PackAsTool`, command `spotifyer`). The distributed artifact is the `.nupkg` attached to each GitHub Release by the manual-only `release-cli` workflow (`.github/workflows/release-cli.yml`); users `gh release download` it and `dotnet tool install --add-source <dir>`, so `dotnet pack` locally is only for testing unreleased changes. `<Version>` in `Spotifyer.Cli.csproj` is the single source of the package version *and* the release tag (`v<version>`) — the workflow reads it via `dotnet msbuild -getProperty:Version` and refuses to run if that tag already exists. The workflow keeps only the four newest releases, deleting older ones and their tags.
- **`Spotifyer.AppHost` / `Spotifyer.ServiceDefaults`** — .NET Aspire orchestration and telemetry/health defaults.

### Invariants to preserve

These are load-bearing design decisions; breaking them silently corrupts data or counters:

1. **Single writer.** All mutations flow through the Function. The CLI is read/forward-only. This is what makes `TableStatsStore`'s read-modify-write aggregate counters race-free — do not add a second writer (e.g. CLI writing storage directly) without rethinking the stats path.

2. **Dedup key is centralized and must be identical across both write paths.** `Keys.NaturalKey` (= `sha1(played-at-second | track-uri-or-name | normalized-artist)`) and `Keys.NameKey` (trim/lowercase/collapse-whitespace, then `%xx`-escape the chars Azure Table keys forbid: `/ \ # ?` + control chars — the name key doubles as the artists RowKey) are the *only* place keys are computed. The GDPR importer and the API sync both go through `PlayIngestor`, which calls these. If you change normalization or the key recipe, existing rows will stop deduping against new ones.

3. **`PlayIngestor.IngestBatchAsync` is the one write path.** Per play: upsert artist (reconcile) → try-insert play (dedup) → update stats. Both `POST /api/import` (GDPR) and the API sync funnel through it. Add new ingestion sources here, not by writing stores directly.

4. **Two sources, one store, reconciled by artist name.** GDPR import creates artists with `SpotifyId = null`; a later API play for the same normalized name *backfills* the Spotify ID and keeps the earliest `FirstSeenUtc`. See `TableArtistStore.UpsertAsync`. `ms_played` is real for GDPR but a *duration proxy* for API plays — hence the "minutes approximate" warning when API plays are present.

5. **Everything is UTC.** Plays are partitioned by UTC year (`PlayEntity.PartitionKey` = `"2025"`), year queries use UTC boundaries (`TimeWindow`), and timestamps are ISO8601 truncated to whole seconds. The Function runs in UTC.

### Storage model (Azure Tables)

Table names in `Storage/TableNames`: `plays`, `artists`, `syncstate`, `tokens`, `meta`.
- `plays`: PartitionKey = UTC year, RowKey = natural key. **Inserts dedup via a caught 409** (`AddEntityAsync` → `RequestFailedException.Status == 409` ⇒ "already present").
- `artists`: single `"artist"` partition, RowKey = name key. Genre enrichment (`POST /api/enrich` → `GenreEnrichmentService`, Function-side only per invariant 1) adds pipe-joined `Genres` plus a `GenresUpdatedUtc` watermark — null means never enriched; set-with-empty-genres means no confident match (kept out of the pending set; `?refresh=true` re-includes them). **The genre source is MusicBrainz, matched by artist name** (`MusicBrainzGenreSource`: search → genre lookup, 2 requests/artist at their 1 req/s limit, conservative match rule — Spotify's `genres` field returns empty arrays for 2026-era apps, and name matching covers GDPR-only artists anyway). Each enrich run is server-capped (default 50) to fit Azure's HTTP window; the CLI loops rounds until `Remaining` is 0.
- `meta/stats`: one entity holding O(1) aggregate counters (`status` reads this instead of scanning).
- `top` has **no server-side aggregation** — it scans one year-partition and groups in memory (fine at personal scale). The ranking commands' `--month` is a filter *within* that year partition (UTC calendar month; `TimeWindow.ForMonthUtc` bounds on the Table side, `Aggregations.InMonth` on the analytics side), not a new partition or index. The same pattern powers all of `Core/Analytics/`: `AnalyticsService` loads year lists via `IPlayStore.GetYearAsync` and delegates the math to the pure functions in `Aggregations` — full-year (and, for `artist`/`forgotten`, full-history) in-memory scans are the sanctioned approach; do not add caches, new tables, or aggregation pipelines for reads. Track identity for `top-tracks` is a **query-time** key (`Aggregations.TrackKey`), deliberately not part of `Keys.cs`.

### Auth flow

OAuth2 **PKCE login runs in the CLI** (it has a browser; `Auth/SpotifyLoginFlow.cs`), then forwards the token to `POST /api/auth/token`. The **Function owns the token** (in the `tokens` table) and refreshes it headlessly via `SpotifyClientFactory` + `PKCEAuthenticator.TokenRefreshed`, writing the rotated token back. Two hard-won rules in that handler: the save is **synchronous** (rotated refresh tokens are single-use; a fire-and-forget write can be discarded when the Flex instance is torn down, stranding a consumed token), and a refresh response with an empty `refresh_token` (Spotify's "no rotation" case) must **keep the previous refresh token** — persisting it verbatim once bricked auth until re-login. Capture that fallback **before** constructing the `PKCEAuthenticator`: the library writes each refresh response into the very token object it was handed *before* raising `TokenRefreshed`, so reading `stored.Token.RefreshToken` inside the handler yields the response's empty value (that no-op fallback silently stranded the token again from Sep to Dec 2026). `SpotifyClientFactoryTests` drives a real refresh through `FakeSpotifyHttpClient` to pin this. `StoredToken.CanRefresh` is the shared "usable token" test — the factory rejects tokens without it, and `status` reports them as logged out. Recently-played retains only ~50 plays, so the `SyncTimer` (`0 0 */2 * * *` = every 2 hours, on the even UTC hours) is forward-only incremental capture — it cannot backfill; GDPR import is the only way to get historical years. The cadence is sized to that buffer (the busiest 2-hour window in 2026 GDPR data held 40 plays; the old Mon/Thu/Sat schedule overflowed on most listening days) — don't stretch it without re-checking. Nearly every run refreshes the token (access tokens last 1 h), which is why the refresh rules above matter.

### Deployment (`iac/`)

Subscription-scope Bicep (`iac/main.bicep` creates the RG, `iac/resources.bicep` the resources) deployed by the manual-only `deploy` workflow (`.github/workflows/deploy.yml`, OIDC — no stored credentials); `infra.yml` runs the Bicep alone and is also what `deploy.yml` calls as a reusable workflow. All storage access is identity-based: **in Azure, `ConnectionStrings__tables` holds the table-service *URI*, not a connection string** — the Aspire table client switches to `DefaultAzureCredential` on URI input, so the same `Program.cs` works against Azurite (connection string) and Azure (managed identity). Never set `WEBSITE_TIME_ZONE` on the function app (invariant 5: everything is UTC). Application Insights is **on in prod** (`enableApplicationInsights=true` in `main.bicepparam`; 1 GB/day cap) — the OTel exporter in the Functions `Program.cs` activates only when `APPLICATIONINSIGHTS_CONNECTION_STRING` is present, so local runs stay exporter-free. Bootstrap + runbook: `iac/README.md`.

## Conventions

- **Keep entry-point / startup files thin.** A `Program.cs` (CLI, Functions, AppHost) should contain only composition-root wiring — build the host/command tree and run it, nothing more. Push command definitions, handlers, and any real logic into services, builders, or extension methods. Existing examples to follow: the CLI's `CommandFactory.CreateRootCommand()`, Storage's `AddSpotifyerStorage()` / `EnsureTablesAsync()` extension methods, and Aspire's `AddServiceDefaults()`. Adding non-wiring logic directly to a `Program.cs` is a smell — extract it.
- **Prefer primary constructors.** Use C# primary constructors for classes/structs whenever possible — especially DI services that just capture dependencies into fields (e.g. `public sealed class PlayIngestor(IArtistStore artists, IPlayStore plays, IStatsStore stats)` instead of an explicit constructor + field assignments). Fall back to a classic constructor only when the body needs validation, transformation, or other logic the primary-constructor form can't express.
- **One public type per file, named after the file.** `Abstractions/`, `Storage/Entities/`, `Core/Auth/` and the test fakes all follow this — a DTO or summary record returned by a service lives in its own file next to it, not stapled to the bottom of the service. Two sanctioned exceptions: a `Models.cs` may group several small standalone DTOs (`Core/Abstractions/Models.cs`, `Core/Domain/Models.cs`), and `Contracts/ApiContracts.cs` deliberately keeps every HTTP DTO in one file so CLI/Function drift shows up in a single diff.
- **Files end without a trailing newline**, and line endings are LF (enforced by `.gitattributes`). New files must match, or they show up as spurious whitespace diffs.
- **Format C# files before saving.** Run the formatter so saved files match the repo style (`dotnet format <project-or-solution>`, or the IDE's format-document). Don't leave inconsistent indentation, trailing whitespace, or stray blank lines in committed code.
