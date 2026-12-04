# Spotifyer

A cloud-shaped POC that tracks your Spotify listening and answers questions about your artists:

- **New artists this year** (or any year) and **new since the last sync**.
- **Most-played artists for a year**, by play count or minutes.

It is built as a small distributed app:

```
Spotifyer.Cli  ──HTTP──>  Spotifyer.Functions  ──>  Azure Table Storage
(thin client)            (timer sync + HTTP API)    (Azurite locally)
       │                          ▲
       └ local PKCE login,        └ scheduled sync (every 2 h, UTC) + on-demand
         local GDPR parsing
```

| Project | Role |
|---------|------|
| `Spotifyer.Core` | Domain, dedup keys, Spotify gateway + sync algorithm, GDPR parser, store **interfaces** |
| `Spotifyer.Storage` | Azure Table Storage implementations of those interfaces |
| `Spotifyer.Functions` | .NET 10 isolated worker: timer-triggered sync + HTTP endpoints |
| `Spotifyer.Cli` | `System.CommandLine` thin client over the HTTP API |
| `Spotifyer.AppHost` | .NET Aspire orchestration (Azurite + Functions) |
| `Spotifyer.ServiceDefaults` | Aspire defaults (telemetry/health) |

### Two data sources, one store

| Source | How | Covers |
|--------|-----|--------|
| Spotify Web API (recently-played) | `SyncTimer` (every 2 h) + `POST /api/sync` | New plays going forward. The API only retains ~your last 50 plays, so this is forward-only — it can't backfill. |
| Spotify GDPR "Extended streaming history" export | `spotifyer import` → `POST /api/import` | Full historical listening (2024/2025). The only way to get past years. |

Plays are deduped by a deterministic natural key (`sha1(played-at-second + track + artist)`), so repeated
syncs, re-imports, and API/import overlap all collapse to one row — every write is idempotent. Artists are
matched by normalized name, so an API play (which has a Spotify artist ID) enriches the same artist a
GDPR import created by name only.

## Prerequisites

- **.NET 10 SDK**, **Docker Desktop** (for the Azurite emulator), and the Azure Functions Core Tools (`func`).
- A free **Spotify app** (one-time): [Developer Dashboard](https://developer.spotify.com/dashboard) → Create app →
  add redirect URI `http://127.0.0.1:5543/callback` (use `127.0.0.1`, not `localhost`) → copy the **Client ID**
  (no secret needed; PKCE). For history, request *Account → Privacy → Download your data → Extended streaming
  history* (arrives in ~1–5 days).

## Run it locally

### Option A — Aspire (full orchestration)

```powershell
dotnet run --project src/Spotifyer.AppHost
```

Aspire starts the **Azurite** container and the **Functions** host, and opens the dashboard. Copy the
`functions` endpoint URL from the dashboard and point the CLI at it:

```powershell
$env:SPOTIFYER_API_URL = "http://localhost:<port-from-dashboard>"
dotnet run --project src/Spotifyer.Cli -- status
```

### Option B — Functions host directly (simplest for CLI iteration)

```powershell
# 1. Storage emulator
docker run -d --name azurite -p 10000:10000 -p 10001:10001 -p 10002:10002 mcr.microsoft.com/azure-storage/azurite

# 2. Functions host (reads local.settings.json -> Azurite, listens on :7071)
func start --port 7071 --script-root src/Spotifyer.Functions   # or run from that folder

# 3. CLI (defaults to http://localhost:7071)
dotnet run --project src/Spotifyer.Cli -- import samples/Streaming_History_Audio_sample.json
dotnet run --project src/Spotifyer.Cli -- status
dotnet run --project src/Spotifyer.Cli -- new-artists --year 2024
dotnet run --project src/Spotifyer.Cli -- top --year 2025 --by minutes
dotnet run --project src/Spotifyer.Cli -- login --client-id <YOUR_CLIENT_ID>   # browser; token is sent to the Function
dotnet run --project src/Spotifyer.Cli -- sync
```

The base URL is resolved as `--api-url` flag > `$SPOTIFYER_API_URL` > saved config (`spotifyer config set-url`) >
`http://localhost:7071`. The API key — sent as the `x-functions-key` header for a deployed Function (local
`func` does not enforce keys) — is resolved as `$SPOTIFYER_API_KEY` > saved config (`spotifyer config set-key`).

## CLI commands

| Command | Behavior |
|---|---|
| `login --client-id <id> [--port 5543]` | Local PKCE browser flow → `POST /api/auth/token` (Function stores the token in Tables). |
| `sync` | `POST /api/sync` — pull recently-played now. |
| `import <path> [--dry-run]` | Parse a GDPR export locally; POST play batches to `/api/import`. `--dry-run` only counts. |
| `new-artists [--year] [--since-last-sync] [--limit]` | First-heard artists. |
| `top [--year] [--month] [--by plays\|minutes] [--limit]` | Most-played artists for a year, or one UTC month of it. |
| `top-tracks [--year] [--month] [--by plays\|minutes] [--limit]` | Most-played tracks for a year or month. |
| `top-genres [--year] [--month] [--by plays\|minutes] [--limit]` | Most-played genres for a year or month (needs `enrich`). |
| `wrapped [--year]` | Year-in-review: totals, top artist/track, plays by month, skip rate. |
| `artist <name>` | Deep-dive one artist: first heard, plays per year, top tracks. |
| `compare <yearA> <yearB> [--limit]` | Two years side by side: shared, discovered, dropped artists. |
| `forgotten [--min-plays] [--limit]` | Artists you once played heavily but haven't touched in a year. |
| `clock [--year]` | Plays by hour of day and day of week (UTC). |
| `history [--limit]` | Most recent plays. |
| `milestones` | Play-count milestones, data-span facts, artist anniversaries. |
| `enrich [--max] [--refresh]` | Backfill genres from MusicBrainz, matched by artist name (no login needed). |
| `export [--output] [--year]` | Download all plays to a local JSON (or `--format csv`) file. |
| `report [--year] [--output]` | Generate a self-contained HTML year-in-review with charts. |
| `status` | Counts, coverage, last sync, auth state. |
| `config` | Show the resolved API URL and API key (masked) and which sources they came from. |
| `config set-url <url>` | Save a permanent API base URL (to `%APPDATA%\Spotifyer\config.json`). |
| `config clear-url` | Remove the saved URL (revert to env var / default). |
| `config set-key <key>` | Save the Function API key (plain text in the same config file; `$SPOTIFYER_API_KEY` still overrides). |
| `config clear-key` | Remove the saved key (revert to env var / none). |

Every query command also takes `--format table|json|csv` (default `table`) — `json` emits the raw API
response for scripting/jq, `csv` is Excel-ready. See [`HANDBOOK.md`](HANDBOOK.md) for a task-oriented
guide with example output for every command.

## Install the CLI

The CLI is packaged as a .NET global tool (command name `spotifyer`), and every
[release](https://github.com/toojla/Spotifyer/releases) carries the built `.nupkg` as an asset — so
installing needs no clone, no build, and no GitHub account:

```powershell
$dir = Join-Path $env:TEMP 'spotifyer-cli'
New-Item -ItemType Directory -Force $dir | Out-Null
$asset = (Invoke-RestMethod https://api.github.com/repos/toojla/Spotifyer/releases/latest).assets |
         Where-Object name -like '*.nupkg'
Invoke-WebRequest $asset.browser_download_url -OutFile (Join-Path $dir $asset.name)
dotnet tool install --global --add-source $dir Spotifyer.Cli
spotifyer config set-url http://localhost:7237    # point it at your Function (Aspire port or deployed URL)
spotifyer status
```

With the [GitHub CLI](https://cli.github.com/) installed, the download is a one-liner instead — no tag
argument means the newest release:

```powershell
gh release download --repo toojla/Spotifyer --pattern '*.nupkg' --dir $dir --clobber
```

To upgrade later, re-run whichever download you used and swap `install` for `update`:

```powershell
dotnet tool update --global --add-source $dir Spotifyer.Cli
```

Uninstall with `dotnet tool uninstall --global Spotifyer.Cli`.

### Build the package locally instead

Useful for trying a change that hasn't been released yet:

```powershell
dotnet pack src/Spotifyer.Cli -c Release          # -> src/Spotifyer.Cli/nupkg/Spotifyer.Cli.<version>.nupkg
dotnet tool install --global --add-source src/Spotifyer.Cli/nupkg Spotifyer.Cli
```

### Cut a release

Bump `<Version>` in `src/Spotifyer.Cli/Spotifyer.Cli.csproj` and merge that, then run the release
workflow from the Actions tab or with `gh workflow run release-cli.yml`. It builds, tests, packs, and
publishes a release tagged `v<version>` with the `.nupkg` attached. Only the **four newest releases**
are kept — older ones are deleted along with their tags at the end of each run. Running it twice on the
same version fails deliberately, so a release always corresponds to a real version bump.

## Deploy to Azure

The `iac/` folder holds subscription-scope Bicep that provisions everything (resource group, storage,
Flex Consumption plan, function app — all storage access via managed identity), and
`.github/workflows/deploy.yml` builds, tests, and deploys it — trigger it manually from the Actions tab
or `gh workflow run deploy.yml`. One-time OIDC bootstrap, local deploy commands, and the full
verification checklist live in [`iac/README.md`](iac/README.md).

```powershell
# Deploy (or dry-run with --what-if) straight from your machine:
az deployment sub create --location swedencentral `
  --template-file iac/main.bicep --parameters iac/main.bicepparam

# Then point the CLI at it and seed the token:
$key = az functionapp keys list -g rg-spotifyer-prod -n <funcName> --query "functionKeys.default" -o tsv
spotifyer config set-url https://<funcName>.azurewebsites.net
spotifyer config set-key $key                  # or $env:SPOTIFYER_API_KEY per session
spotifyer login --client-id <YOUR_CLIENT_ID>   # PKCE stays local; no Spotify redirect-URI changes
```

## Tests

```powershell
dotnet test
```

- Unit tests run against in-memory store fakes (dedup, API↔GDPR reconciliation, sync cursor).
- `TableStorageIntegrationTests` runs the **real** Table stores against Azurite — it auto-skips if Azurite isn't
  reachable on `UseDevelopmentStorage=true`, so start the emulator (Option B step 1) to include it.

## Notes & caveats (POC)

- **"Year" = UTC.** Plays are partitioned by UTC year and queries use UTC boundaries (the Function runs in UTC).
- **No server-side aggregation in Table Storage.** `top` aggregates a single year-partition in memory; a maintained
  `meta/stats` entity keeps `status` O(1). Fine at personal scale.
- **Single writer.** Race-free counters rely on all writes flowing through the Function (the CLI never writes storage).
- **Token storage.** The refresh token sits in a `tokens` table entity — fine for a personal POC; Azure Key Vault is
  the hardening path. The scheduled `SyncTimer` refreshes and writes the rotated token back.
- **Recently-played retains ~50 plays**, so the sync runs every 2 hours; it would only miss plays if you listened to
  >50 tracks within two hours (inherent API limit; the GDPR import covers history and any gaps).
