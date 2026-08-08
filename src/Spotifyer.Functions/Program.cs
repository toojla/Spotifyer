using Azure.Data.Tables;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Spotifyer.Core.Analytics;
using Spotifyer.Core.Auth;
using Spotifyer.Core.Enrichment;
using Spotifyer.Storage;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();

// Table Storage client from the Aspire-provided "tables" connection.
builder.AddAzureTableServiceClient("tables");

builder.Services.AddSpotifyerStorage();
builder.Services.AddSingleton<SpotifyClientFactory>();
builder.Services.AddSingleton<AnalyticsService>();

// MusicBrainz asks for a meaningful User-Agent as a condition of its free (1 req/s) API.
builder.Services.AddHttpClient<IGenreSource, MusicBrainzGenreSource>(client =>
{
    client.BaseAddress = new Uri("https://musicbrainz.org/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Spotifyer/1.5 (+https://github.com/toojla/Spotifyer)");
});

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