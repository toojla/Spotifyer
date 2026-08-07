using Azure.Data.Tables;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Spotifyer.Core.Analytics;
using Spotifyer.Core.Auth;
using Spotifyer.Storage;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();

// Table Storage client from the Aspire-provided "tables" connection.
builder.AddAzureTableServiceClient("tables");

builder.Services.AddSpotifyerStorage();
builder.Services.AddSingleton<SpotifyClientFactory>();
builder.Services.AddSingleton<AnalyticsService>();

if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPLICATIONINSIGHTS_CONNECTION_STRING")))
{
    builder.Services.AddOpenTelemetry()
        .UseFunctionsWorkerDefaults()
        .UseAzureMonitorExporter();
}

var host = builder.Build();

// Ensure all tables exist before serving (idempotent).
await StorageRegistration.EnsureTablesAsync(host.Services.GetRequiredService<TableServiceClient>());

host.Run();