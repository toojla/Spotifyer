// Subscription-scope entry point: creates the resource group and deploys all
// Spotifyer resources into it. One command, no pre-steps:
//
//   az deployment sub create --location swedencentral `
//     --template-file iac/main.bicep --parameters iac/main.bicepparam
//
// Add --what-if for a dry run. See iac/README.md for the one-time bootstrap.
targetScope = 'subscription'

@description('Base name used to derive all resource names.')
param baseName string = 'spotifyer'

@description('Environment suffix applied to resource names (e.g. prod).')
param environment string = 'prod'

@description('Region for the resource group and all resources.')
param location string = 'swedencentral'

@description('Provision Application Insights (+ Log Analytics). Off by default; flip and redeploy to enable.')
param enableApplicationInsights bool = false

@description('Optional Entra objectId of a human deployer (az ad signed-in-user show --query id -o tsv); grants table data-plane access for debugging.')
param deployerPrincipalId string = ''

@description('Escape hatch: re-enable storage shared-key auth if an identity-based connection misbehaves.')
param allowSharedKeyAccess bool = false

resource rg 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-${baseName}-${environment}'
  location: location
}

module app 'resources.bicep' = {
  name: 'spotifyer-resources'
  scope: rg
  params: {
    baseName: baseName
    environment: environment
    location: location
    enableApplicationInsights: enableApplicationInsights
    deployerPrincipalId: deployerPrincipalId
    allowSharedKeyAccess: allowSharedKeyAccess
  }
}

output resourceGroupName string = rg.name
output functionAppName string = app.outputs.functionAppName
output functionAppUrl string = 'https://${app.outputs.defaultHostName}'
output storageAccountName string = app.outputs.storageAccountName
