using Aspire.Hosting.Azure;

namespace Aspire.Hosting;

/// <summary>
/// Dashboard context-menu commands that invoke the Functions app's HTTP endpoints,
/// so sync and the read queries can be triggered straight from the Aspire dashboard.
/// </summary>
internal static class FunctionsHttpCommands
{
    public static IResourceBuilder<AzureFunctionsProjectResource> WithFunctionHttpCommands(
        this IResourceBuilder<AzureFunctionsProjectResource> builder) =>
        builder
            .WithHttpCommand("/api/sync", "Sync now", commandName: "sync", commandOptions: new HttpCommandOptions
            {
                Method = HttpMethod.Post,
                Description = "Fetch recently played tracks from Spotify and ingest them.",
                IconName = "ArrowSync",
                IsHighlighted = true,
                // Custom result handling so the 409 "not logged in" body surfaces in the dashboard.
                GetCommandResult = async context =>
                {
                    var body = await context.Response.Content.ReadAsStringAsync(context.CancellationToken);
                    return context.Response.IsSuccessStatusCode
                        ? CommandResults.Success("Sync complete.", body, CommandResultFormat.Json)
                        : CommandResults.Failure($"Sync failed ({(int)context.Response.StatusCode}): {body}");
                },
            })
            .WithHttpCommand("/api/status", "Show status", commandName: "status", commandOptions: new HttpCommandOptions
            {
                Method = HttpMethod.Get,
                Description = "Aggregate play/artist counters plus sync and login state.",
                IconName = "Info",
                ResultMode = HttpCommandResultMode.Json,
            })
            .WithHttpCommand("/api/new-artists", "New artists (this year)", commandName: "new-artists", commandOptions: new HttpCommandOptions
            {
                Method = HttpMethod.Get,
                Description = "Artists first heard in the current UTC year.",
                IconName = "MusicNote2",
                ResultMode = HttpCommandResultMode.Json,
            })
            .WithHttpCommand("/api/top", "Top artists (this year)", commandName: "top", commandOptions: new HttpCommandOptions
            {
                Method = HttpMethod.Get,
                Description = "Top artists by play count for the current UTC year.",
                IconName = "Trophy",
                ResultMode = HttpCommandResultMode.Json,
            });
}
