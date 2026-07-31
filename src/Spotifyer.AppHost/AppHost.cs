var builder = DistributedApplication.CreateBuilder(args);

// Azure Storage via the Azurite emulator (Docker). Pin the emulator to the default ports so
// "UseDevelopmentStorage=true" (used by AzureWebJobsStorage + the "tables" connection in
// local.settings.json) resolves correctly. Without this, Aspire maps Azurite to random host
// ports while the func tooling forces the default-port connection string from local.settings,
// so the worker dials 127.0.0.1:10002 and is refused.
var storage = builder.AddAzureStorage("storage").RunAsEmulator(emulator =>
    emulator
        .WithBlobPort(10000).WithQueuePort(10001).WithTablePort(10002)
        // Persist data across AppHost restarts: a named data volume PLUS a persistent container
        // lifetime so Aspire reuses the same Azurite container instead of recreating it each run.
        .WithDataVolume()
        .WithLifetime(ContainerLifetime.Persistent));
var tables = storage.AddTables("tables");

// The Functions app: host storage (AzureWebJobsStorage) + our data tables, both from Azurite.
builder.AddAzureFunctionsProject<Projects.Spotifyer_Functions>("functions")
    .WithHostStorage(storage)
    .WithReference(tables)
    .WaitFor(storage)
    .WithExternalHttpEndpoints()
    .WithFunctionHttpCommands();

builder.Build().Run();