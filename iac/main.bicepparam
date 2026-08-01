using 'main.bicep'

param baseName = 'spotifyer'
param environment = 'prod'
param location = 'swedencentral'
param enableApplicationInsights = false
// Optional: your own objectId (az ad signed-in-user show --query id -o tsv) so
// you can browse the tables with --auth-mode login; shared keys are disabled.
param deployerPrincipalId = '7466017c-dc48-479b-8dcd-2a1a97427c89'
