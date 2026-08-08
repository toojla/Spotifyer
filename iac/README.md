# Deploying Spotifyer to Azure

Bicep templates that provision everything the Functions app needs in a personal
Azure subscription, plus the runbook for the GitHub Actions workflow
(`.github/workflows/deploy.yml`) that deploys it.

## What gets provisioned

| Resource | Name | Notes |
| --- | --- | --- |
| Resource group | `rg-spotifyer-prod` | Created by the subscription-scope `main.bicep` |
| Storage account | `stspotifyerprod<hash>` | Standard_LRS; hosts both `AzureWebJobsStorage` and the app's tables; **shared keys disabled** — all access is identity-based |
| Flex Consumption plan | `plan-spotifyer-prod` | FC1, Linux |
| Function app | `func-spotifyer-prod-<hash>` | dotnet-isolated 10.0, system-assigned identity |
| Log Analytics + App Insights | `log-spotifyer-prod` / `appi-spotifyer-prod` | **On in prod** (`enableApplicationInsights=true` in `main.bicepparam`); 30-day retention, 1 GB/day ingestion cap as a cost guardrail |

Identity model: the function app's system-assigned identity gets *Storage Blob
Data Owner* (host storage + deployment package) and *Storage Table Data
Contributor* (app data; `EnsureTablesAsync` creates the tables at startup) on
the storage account. In Azure, `ConnectionStrings__tables` holds the **table
service URI**, not a connection string — the Aspire table client switches to
`DefaultAzureCredential` (= the managed identity) when given a URI.

Deliberately *not* granted (add only if needed):

- **Storage Queue Data Contributor** — no queue triggers; the timer uses blob
  leases. Add it if host logs ever show queue auth failures.
- **Monitoring Metrics Publisher** — App Insights ingestion stays
  connection-string based; identity-based ingestion would need a code change.

## One-time bootstrap (OIDC for GitHub Actions)

The workflow authenticates with OIDC federated credentials — no secret
material is stored in GitHub, only IDs.

```powershell
# 1. App registration + service principal
az ad app create --display-name "spotifyer-github-deploy"    # note the appId
az ad sp create --id <appId>

# 2. Federated credential for this repo's main branch
#    (covers workflow_dispatch runs, which execute on the selected branch ref).
#    Inline JSON gets mangled by PowerShell quoting — pass a file instead.
@'
{
  "name": "spotifyer-main",
  "issuer": "https://token.actions.githubusercontent.com",
  "subject": "repo:toojla/Spotifyer:ref:refs/heads/main",
  "audiences": ["api://AzureADTokenExchange"]
}
'@ | Set-Content fc.json
az ad app federated-credential create --id <appId> --parameters fc.json
Remove-Item fc.json

# 3. Roles on the subscription. Contributor creates the resources; RBAC
#    Administrator is required because the Bicep creates role assignments
#    (Contributor alone cannot). This pair is tighter than Owner.
az role assignment create --assignee <appId> --role "Contributor" `
  --scope /subscriptions/<subId>
az role assignment create --assignee <appId> --role "Role Based Access Control Administrator" `
  --scope /subscriptions/<subId>

# 4. GitHub repo secrets (IDs, not credentials)
gh secret set AZURE_CLIENT_ID       --body <appId>
gh secret set AZURE_TENANT_ID       --body <tenantId>
gh secret set AZURE_SUBSCRIPTION_ID --body <subId>

# 5. Pre-flight: confirm .NET 10 on Flex Consumption in the target region
#    (must list version 10.0; fallback region: westeurope)
az functionapp list-flexconsumption-runtimes --location swedencentral --runtime dotnet-isolated
```

## Deploying

**Via GitHub Actions (normal path):** run the `deploy` workflow (build + test +
infra + app) from the Actions tab, or:

```bash
gh workflow run deploy.yml
gh workflow run infra.yml    # infra only - no build, no app deploy
```

`deploy.yml` calls `infra.yml` as a reusable workflow, so both paths run the
identical Bicep step.

**Locally (same template, e.g. for a dry run):**

```powershell
az deployment sub create --location swedencentral `
  --template-file iac/main.bicep --parameters iac/main.bicepparam --what-if   # dry run
az deployment sub create --location swedencentral `
  --template-file iac/main.bicep --parameters iac/main.bicepparam             # for real
```

Re-runs are idempotent — `--what-if` on an unchanged template shows no changes.

Optional: set `deployerPrincipalId` in `main.bicepparam` to your own objectId
(`az ad signed-in-user show --query id -o tsv`) to be able to browse the tables
with `--auth-mode login` — with shared keys disabled there is no other way.

## Post-deploy: point the CLI and seed the token

```powershell
$app = az deployment sub show --name <deploymentName> --query properties.outputs.functionAppName.value -o tsv
$key = az functionapp keys list -g rg-spotifyer-prod -n $app --query "functionKeys.default" -o tsv

spotifyer config set-url https://$app.azurewebsites.net
spotifyer config set-key $key    # sent as x-functions-key; persisted in %APPDATA%\Spotifyer\config.json
spotifyer login                  # PKCE stays local; forwards the token so the sync timer can run
```

Do the `spotifyer login` promptly: the twice-weekly sync timer (Mon & Thu
06:00 UTC) can't run without a token, and Spotify's recently-played API only
retains ~50 plays.

## Querying telemetry

Application Insights auto-collects HTTP requests, timer executions, Table Storage
dependencies, and ILogger traces (OpenTelemetry → Azure Monitor exporter, gated on
`APPLICATIONINSIGHTS_CONNECTION_STRING` in the Functions `Program.cs`).

```powershell
# Recent requests
az monitor app-insights query --app appi-spotifyer-prod -g rg-spotifyer-prod `
  --analytics-query "requests | order by timestamp desc | take 20"

# Did the sync timer run, and what did it log?
az monitor app-insights query --app appi-spotifyer-prod -g rg-spotifyer-prod `
  --analytics-query "traces | where timestamp > ago(7d) | where message contains 'sync' | order by timestamp desc"
```

Live view: portal → `appi-spotifyer-prod` → Live metrics (hit `/api/status` and watch).

## Verification checklist

1. App running: `az functionapp show -g rg-spotifyer-prod -n <app> --query state` → `Running`
2. All functions indexed: `az functionapp function list -g rg-spotifyer-prod -n <app> -o table` → 7 entries incl. `SyncTimer` (the workflow's smoke step checks this too)
3. HTTP + managed identity: `curl https://<app>.azurewebsites.net/api/status -H "x-functions-key: $key"` → 200 (a 200 proves the host started, meaning `EnsureTablesAsync` succeeded over MI)
4. Tables exist: `az storage table list --account-name <acct> --auth-mode login -o table` → `plays, artists, syncstate, tokens, meta` (needs `deployerPrincipalId` set)
5. Write path: `spotifyer import samples/Streaming_History_Audio_sample.json` then `spotifyer status` → non-zero counts
6. Sync: `spotifyer login` then `spotifyer sync` → confirms token storage and outbound Spotify calls
7. Timer: wait for the next Mon/Thu 06:00 UTC, or trigger immediately with the `_master` key: `POST https://<app>.azurewebsites.net/admin/functions/SyncTimer` with body `{"input":""}`

## Known wrinkles

- **First-deploy RBAC lag**: role assignments can take a few minutes to
  propagate, so the very first start may log 403s from `EnsureTablesAsync` and
  crash-loop briefly. It self-heals; `az functionapp restart -g rg-spotifyer-prod -n <app>` is the nudge.
- **`Azure/functions-action` + Flex**: the workflow uses `sku: flexconsumption`
  with `remote-build: false`. If the action misbehaves, the fallback is
  `az functionapp deployment source config-zip` (see the comment in `deploy.yml`).
- **Identity-based tables misbehaving**: escape hatch is the
  `allowSharedKeyAccess=true` param plus switching the `ConnectionStrings__tables`
  app setting to a full connection string.
- **Never set `WEBSITE_TIME_ZONE`** — the whole app assumes UTC (plays are
  partitioned by UTC year; the sync timer schedule is UTC).
