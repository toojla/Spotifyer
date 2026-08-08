// Resource-group-scope module with everything Spotifyer needs to run in Azure.
// Deployed by main.bicep (subscription scope), which creates the resource group.
//
// Design notes:
// - One storage account serves both the Functions host (AzureWebJobsStorage) and
//   the app's `tables` data. All access is identity-based; shared keys are off
//   by default (allowSharedKeyAccess is the escape hatch).
// - App tables (plays/artists/syncstate/tokens/meta) are NOT declared here —
//   the Functions app creates them at startup via EnsureTablesAsync.

@description('Base name used to derive resource names.')
param baseName string

@description('Environment suffix applied to resource names (e.g. prod).')
param environment string

@description('Region for all resources.')
param location string

@description('Provision Log Analytics + Application Insights and set APPLICATIONINSIGHTS_CONNECTION_STRING (the exporter gate in the Functions Program.cs).')
param enableApplicationInsights bool

@description('Optional Entra objectId of a human deployer; grants table data-plane access for debugging (shared keys are disabled).')
param deployerPrincipalId string

@description('Escape hatch: re-enable storage shared-key auth if an identity-based connection misbehaves.')
param allowSharedKeyAccess bool

var nameSuffix = '${baseName}-${environment}'

// ---------- Storage (host + app data) ----------

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: take('st${baseName}${environment}${uniqueString(resourceGroup().id)}', 24)
  location: location
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowBlobPublicAccess: false
    allowSharedKeyAccess: allowSharedKeyAccess
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
}

// Container the Flex Consumption platform pulls the deployed app package from.
resource deploymentsContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: 'deployments'
}

// ---------- Optional telemetry ----------

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = if (enableApplicationInsights) {
  name: 'log-${nameSuffix}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    // Cost guardrail: personal-scale telemetry uses a fraction of this, but the
    // cap makes a runaway-ingestion bill impossible.
    workspaceCapping: {
      dailyQuotaGb: 1
    }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = if (enableApplicationInsights) {
  name: 'appi-${nameSuffix}'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

// ---------- Flex Consumption plan + Function app ----------

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: 'plan-${nameSuffix}'
  location: location
  kind: 'functionapp'
  sku: {
    name: 'FC1'
    tier: 'FlexConsumption'
  }
  properties: {
    reserved: true // Linux
  }
}

// FUNCTIONS_WORKER_RUNTIME / FUNCTIONS_EXTENSION_VERSION are intentionally absent
// (Flex derives them from functionAppConfig.runtime), as is WEBSITE_RUN_FROM_PACKAGE
// (unsupported on Flex). Never add WEBSITE_TIME_ZONE: the app assumes UTC everywhere
// (plays partitioned by UTC year, sync timer in UTC — CLAUDE.md invariant #5).
var baseAppSettings = [
  {
    name: 'AzureWebJobsStorage__accountName'
    value: storage.name
  }
  {
    // A URI (not a connection string) flips the Aspire table client to
    // DefaultAzureCredential, i.e. this app's system-assigned identity.
    name: 'ConnectionStrings__tables'
    value: storage.properties.primaryEndpoints.table
  }
]

var appInsightsSettings = enableApplicationInsights
  ? [
      {
        name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
        // Safe despite the conditional resource: this branch is only taken
        // when enableApplicationInsights is true, so the resource exists.
        value: appInsights!.properties.ConnectionString
      }
    ]
  : []

resource functionApp 'Microsoft.Web/sites@2024-04-01' = {
  name: 'func-${nameSuffix}-${uniqueString(resourceGroup().id)}'
  location: location
  kind: 'functionapp,linux'
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    functionAppConfig: {
      deployment: {
        storage: {
          type: 'blobContainer'
          value: '${storage.properties.primaryEndpoints.blob}${deploymentsContainer.name}'
          authentication: { type: 'SystemAssignedIdentity' }
        }
      }
      runtime: {
        name: 'dotnet-isolated'
        version: '10.0'
      }
      scaleAndConcurrency: {
        maximumInstanceCount: 40
        instanceMemoryMB: 2048
      }
    }
    siteConfig: {
      appSettings: concat(baseAppSettings, appInsightsSettings)
    }
  }
}

// ---------- Data-plane RBAC ----------
// Deliberately omitted:
// - Storage Queue Data Contributor: no queue triggers here (timer uses blob
//   leases). Add it if host logs ever show queue auth failures.
// - Monitoring Metrics Publisher: App Insights ingestion stays connection-string
//   based; identity-based ingestion would need a code change in Program.cs.

// Required for identity-based AzureWebJobsStorage (host container + timer
// singleton blob leases); also lets the platform read the deployment package.
var storageBlobDataOwner = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions', 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b')

// The app's data path: EnsureTablesAsync creates tables at startup, then
// entities are read/written continuously.
var storageTableDataContributor = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions', '0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3')

resource appBlobOwner 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, functionApp.id, storageBlobDataOwner)
  scope: storage
  properties: {
    principalId: functionApp.identity.principalId
    roleDefinitionId: storageBlobDataOwner
    principalType: 'ServicePrincipal'
  }
}

resource appTableContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, functionApp.id, storageTableDataContributor)
  scope: storage
  properties: {
    principalId: functionApp.identity.principalId
    roleDefinitionId: storageTableDataContributor
    principalType: 'ServicePrincipal'
  }
}

// With shared keys off, this grant is the only way a human can browse the
// tables (portal Storage Browser / az with --auth-mode login).
resource deployerTableContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(deployerPrincipalId)) {
  name: guid(storage.id, deployerPrincipalId, storageTableDataContributor)
  scope: storage
  properties: {
    principalId: deployerPrincipalId
    roleDefinitionId: storageTableDataContributor
    principalType: 'User'
  }
}

output functionAppName string = functionApp.name
output defaultHostName string = functionApp.properties.defaultHostName
output storageAccountName string = storage.name
