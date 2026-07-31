using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using Spotifyer.Core.Auth;
using Spotifyer.Core.Contracts;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Import;

namespace Spotifyer.Cli;

/// <summary>
/// Builds the CLI command tree (options, arguments, and handlers). Program.cs is just the
/// composition root that runs whatever this returns, so all command logic lives here.
/// </summary>
public static class CommandFactory
{
    private const int ImportBatchSize = 500;

    // Shared, recursive so every subcommand inherits it.
    private static readonly Option<string> ApiUrlOption = new("--api-url")
    {
        Description = "Base URL of the Spotifyer Function. Precedence: this flag > $SPOTIFYER_API_URL > saved config ('spotifyer config set-url') > http://localhost:7071.",
        DefaultValueFactory = _ => ResolveApiUrl(),
        Recursive = true,
    };

    /// <summary>Entry point used by Program.cs: parse and run the command tree.</summary>
    public static Task<int> RunAsync(string[] args) =>
        CreateRootCommand().Parse(args).InvokeAsync();

    public static RootCommand CreateRootCommand()
    {
        var root = new RootCommand("Spotifyer - thin client for the Spotifyer Function API.");
        root.Options.Add(ApiUrlOption);
        root.Subcommands.Add(BuildLoginCommand());
        root.Subcommands.Add(BuildSyncCommand());
        root.Subcommands.Add(BuildImportCommand());
        root.Subcommands.Add(BuildNewArtistsCommand());
        root.Subcommands.Add(BuildTopCommand());
        root.Subcommands.Add(BuildStatusCommand());
        root.Subcommands.Add(BuildConfigCommand());
        return root;
    }

    private static ApiClient Api(ParseResult pr) =>
        new(pr.GetValue(ApiUrlOption)!, ResolveApiKey());

    // Effective API URL when --api-url is not passed explicitly: env var > saved config > default.
    private static string ResolveApiUrl() =>
        Environment.GetEnvironmentVariable("SPOTIFYER_API_URL")
        ?? CliConfig.Load().ApiUrl
        ?? "http://localhost:7071";

    // Effective Function API key (x-functions-key header): env var > saved config > none.
    private static string? ResolveApiKey() =>
        Environment.GetEnvironmentVariable("SPOTIFYER_API_KEY")
        ?? CliConfig.Load().ApiKey;

    // Never print the full key: enough to recognize it, useless to copy.
    private static string Mask(string key) =>
        key.Length <= 8 ? "********" : $"{key[..4]}...{key[^4..]}";

    // Sets a handler that turns a failure to reach the Function into a concise, actionable message
    // (instead of an unhandled exception + stack trace). Use for every command that calls the API.
    private static void SetApiAction(Command command, Func<ParseResult, CancellationToken, Task<int>> action) =>
        command.SetAction(async (pr, ct) =>
        {
            try
            {
                return await action(pr, ct);
            }
            catch (HttpRequestException ex)
            {
                ConsoleOutput.Error($"Could not reach the Spotifyer API: {ex.Message}");
                Console.Error.WriteLine("Is the Function host running? Start the AppHost in Visual Studio, or run:");
                Console.Error.WriteLine("  func start --script-root src/Spotifyer.Functions");
                Console.Error.WriteLine("Check which URL the CLI is using with 'spotifyer config'.");
                return 1;
            }
        });

    private static Command BuildLoginCommand()
    {
        var clientIdOption = new Option<string?>("--client-id") { Description = "Spotify app Client ID (from the Developer Dashboard)." };
        var portOption = new Option<int>("--port")
        {
            Description = "Local callback port; must match the dashboard redirect URI http://127.0.0.1:PORT/callback.",
            DefaultValueFactory = _ => 5543,
        };
        var command = new Command("login", "Authorize with Spotify (browser PKCE) and send the token to the Function.");
        command.Options.Add(clientIdOption);
        command.Options.Add(portOption);
        command.SetAction(async (pr, ct) =>
        {
            var clientId = pr.GetValue(clientIdOption);
            if (string.IsNullOrWhiteSpace(clientId))
            {
                ConsoleOutput.Error("Pass --client-id <id> (create a free app at the Spotify Developer Dashboard).");
                return 1;
            }

            try
            {
                var stored = await new SpotifyLoginFlow().LoginAsync(clientId, pr.GetValue(portOption), ct);
                await Api(pr).PostAsync<TokenRequest, object>("api/auth/token",
                    new TokenRequest { ClientId = stored.ClientId, Token = stored.Token }, ct);
                Console.WriteLine("Login successful. Token stored in the Function. You can now run 'spotifyer sync'.");
                return 0;
            }
            catch (Exception ex)
            {
                ConsoleOutput.Error($"Login failed: {ex.Message}");
                return 1;
            }
        });
        return command;
    }

    private static Command BuildSyncCommand()
    {
        var command = new Command("sync", "Trigger an immediate sync on the Function.");
        SetApiAction(command, async (pr, ct) =>
        {
            var response = await Api(pr).PostRawAsync("api/sync", new { }, ct);
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                ConsoleOutput.Error(await response.Content.ReadAsStringAsync(ct));
                return 1;
            }
            response.EnsureSuccessStatusCode();
            var s = await response.Content.ReadFromJsonAsync<SyncResponse>(ct);
            Console.WriteLine($"Pages fetched:  {s?.Pages}");
            Console.WriteLine($"Inserted plays: {s?.Inserted}");
            Console.WriteLine($"Deduped plays:  {s?.Deduped}");
            return 0;
        });
        return command;
    }

    private static Command BuildImportCommand()
    {
        var pathArg = new Argument<string>("path") { Description = "Folder, .zip, or .json from a Spotify 'Extended streaming history' export." };
        var dryRunOption = new Option<bool>("--dry-run") { Description = "Parse and count locally without sending to the Function." };
        var command = new Command("import", "Parse a GDPR export locally and POST plays to the Function.");
        command.Arguments.Add(pathArg);
        command.Options.Add(dryRunOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var path = pr.GetValue(pathArg)!;
            var dryRun = pr.GetValue(dryRunOption);
            var parser = new GdprRecordParser();
            var summary = new GdprParseSummary();

            Console.WriteLine($"{(dryRun ? "Analyzing" : "Importing")} {path} ...");

            if (dryRun)
            {
                var distinct = new HashSet<string>();
                await foreach (var play in parser.ParseAsync(path, summary, ConsoleOutput.Warn, ct))
                {
                    var nameKey = Keys.NameKey(play.ArtistName);
                    distinct.Add(Keys.NaturalKey(play.PlayedAtUtc, play.TrackUri, play.TrackName, nameKey));
                }
                PrintParseSummary(summary);
                Console.WriteLine($"Distinct plays:    {distinct.Count} (would be sent)");
                return 0;
            }

            var api = Api(pr);
            var batch = new List<Play>(ImportBatchSize);
            var inserted = 0;
            var deduped = 0;

            async Task FlushAsync()
            {
                if (batch.Count == 0) return;
                var resp = await api.PostAsync<List<Play>, IngestResponse>("api/import", batch, ct);
                inserted += resp?.Inserted ?? 0;
                deduped += resp?.Deduped ?? 0;
                batch.Clear();
            }

            await foreach (var play in parser.ParseAsync(path, summary, ConsoleOutput.Warn, ct))
            {
                batch.Add(play);
                if (batch.Count >= ImportBatchSize)
                    await FlushAsync();
            }
            await FlushAsync();

            PrintParseSummary(summary);
            Console.WriteLine($"Inserted plays:    {inserted}");
            Console.WriteLine($"Deduped plays:     {deduped}");
            return 0;
        });
        return command;
    }

    private static Command BuildNewArtistsCommand()
    {
        var yearOption = new Option<int?>("--year") { Description = "Calendar year (UTC). Defaults to the current year." };
        var sinceLastSyncOption = new Option<bool>("--since-last-sync") { Description = "Artists first seen since the previous sync." };
        var limitOption = new Option<int?>("--limit") { Description = "Maximum number of artists to list." };
        var command = new Command("new-artists", "List unique artists first heard in a period.");
        command.Options.Add(yearOption);
        command.Options.Add(sinceLastSyncOption);
        command.Options.Add(limitOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var query = new List<string>();
            if (pr.GetValue(sinceLastSyncOption)) query.Add("sinceLastSync=true");
            if (pr.GetValue(yearOption) is int y) query.Add($"year={y}");
            if (pr.GetValue(limitOption) is int l) query.Add($"limit={l}");
            var qs = query.Count > 0 ? "?" + string.Join("&", query) : "";

            var resp = await Api(pr).GetAsync<NewArtistsResponse>($"api/new-artists{qs}", ct);
            Console.WriteLine(resp?.Heading ?? "");
            if (resp is null || resp.Artists.Count == 0)
            {
                Console.WriteLine("  (none)");
                return 0;
            }
            var rows = resp.Artists
                .Select((a, i) => new[] { (i + 1).ToString(), a.Name, a.FirstSeenUtc.Length >= 10 ? a.FirstSeenUtc[..10] : a.FirstSeenUtc })
                .ToList();
            ConsoleOutput.Table(new[] { "#", "Artist", "First seen" }, rows);
            Console.WriteLine($"\n{resp.Artists.Count} artist(s).");
            return 0;
        });
        return command;
    }

    private static Command BuildTopCommand()
    {
        var yearOption = new Option<int?>("--year") { Description = "Calendar year (UTC). Defaults to the current year." };
        var byOption = new Option<string>("--by") { Description = "Rank by 'plays' or 'minutes'.", DefaultValueFactory = _ => "plays" };
        var limitOption = new Option<int>("--limit") { Description = "Number of artists to show.", DefaultValueFactory = _ => 10 };
        var command = new Command("top", "Show your most-played artists for a year.");
        command.Options.Add(yearOption);
        command.Options.Add(byOption);
        command.Options.Add(limitOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var by = (pr.GetValue(byOption) ?? "plays").ToLowerInvariant();
            var query = new List<string> { $"by={by}", $"limit={pr.GetValue(limitOption)}" };
            if (pr.GetValue(yearOption) is int y) query.Add($"year={y}");

            var resp = await Api(pr).GetAsync<TopResponse>($"api/top?{string.Join("&", query)}", ct);
            Console.WriteLine($"Top artists in {resp?.Year} (by {resp?.By})");
            if (resp is null || resp.Artists.Count == 0)
            {
                Console.WriteLine("  (no plays found)");
                return 0;
            }
            var rows = resp.Artists
                .Select((r, i) => new[] { (i + 1).ToString(), r.Name, r.PlayCount.ToString(), r.Minutes.ToString() })
                .ToList();
            ConsoleOutput.Table(new[] { "#", "Artist", "Plays", "Minutes" }, rows);
            if (resp.MinutesApproxWarning)
                ConsoleOutput.Warn("\nNote: minutes for API-sourced plays use track duration, not actual listened time. Imported (GDPR) years are exact.");
            return 0;
        });
        return command;
    }

    private static Command BuildStatusCommand()
    {
        var command = new Command("status", "Show database stats, coverage, sync, and auth state.");
        SetApiAction(command, async (pr, ct) =>
        {
            var s = await Api(pr).GetAsync<StatusResponse>("api/status", ct);
            if (s is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            Console.WriteLine($"Artists:        {s.ArtistCount}");
            Console.WriteLine($"Plays:          {s.PlayCount}  (api: {s.ApiPlayCount}, gdpr: {s.GdprPlayCount})");
            Console.WriteLine($"Coverage:       {s.EarliestPlayUtc ?? "-"}  ->  {s.LatestPlayUtc ?? "-"}");
            Console.WriteLine($"Last sync:      {s.LastRunUtc ?? "never"}");
            Console.WriteLine($"Auth:           {(s.LoggedIn ? (s.TokenExpired ? "logged in (token expired - auto-refreshes)" : "logged in") : "not logged in (run 'spotifyer login')")}");
            Console.WriteLine("\nNote: years are computed in UTC.");
            return 0;
        });
        return command;
    }

    private static Command BuildConfigCommand()
    {
        var command = new Command("config", "Show the resolved API URL and API key and where they come from.");
        command.SetAction(pr =>
        {
            var saved = CliConfig.Load();
            var envUrl = Environment.GetEnvironmentVariable("SPOTIFYER_API_URL");
            var source = envUrl is not null ? "SPOTIFYER_API_URL env var"
                       : saved.ApiUrl is not null ? "saved config"
                       : "built-in default";
            Console.WriteLine($"Config file:   {CliConfig.FilePath}");
            Console.WriteLine($"Saved API URL: {saved.ApiUrl ?? "(none)"}");
            if (envUrl is not null)
                Console.WriteLine($"Env override:  {envUrl}  (SPOTIFYER_API_URL)");
            Console.WriteLine($"Effective:     {ResolveApiUrl()}  (from {source})");

            var envKey = Environment.GetEnvironmentVariable("SPOTIFYER_API_KEY");
            var keySource = envKey is not null ? "SPOTIFYER_API_KEY env var"
                          : saved.ApiKey is not null ? "saved config"
                          : null;
            Console.WriteLine(keySource is null
                ? "API key:       (none - requests are sent without x-functions-key)"
                : $"API key:       {Mask(ResolveApiKey()!)}  (from {keySource})");
            return 0;
        });
        command.Subcommands.Add(BuildConfigSetUrlCommand());
        command.Subcommands.Add(BuildConfigClearUrlCommand());
        command.Subcommands.Add(BuildConfigSetKeyCommand());
        command.Subcommands.Add(BuildConfigClearKeyCommand());
        return command;
    }

    private static Command BuildConfigSetUrlCommand()
    {
        var urlArg = new Argument<string>("url") { Description = "Base URL to save, e.g. http://localhost:7237" };
        var command = new Command("set-url", "Save a permanent API base URL to the config file.");
        command.Arguments.Add(urlArg);
        command.SetAction(pr =>
        {
            var url = pr.GetValue(urlArg)!;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                ConsoleOutput.Error("Provide an absolute http(s) URL, e.g. http://localhost:7237");
                return 1;
            }
            var cfg = CliConfig.Load();
            cfg.ApiUrl = url.TrimEnd('/');
            cfg.Save();
            Console.WriteLine($"Saved API URL: {cfg.ApiUrl}");
            Console.WriteLine($"Config file:   {CliConfig.FilePath}");
            if (Environment.GetEnvironmentVariable("SPOTIFYER_API_URL") is not null)
                ConsoleOutput.Warn("Note: SPOTIFYER_API_URL is set and overrides the saved URL for this session.");
            return 0;
        });
        return command;
    }

    private static Command BuildConfigClearUrlCommand()
    {
        var command = new Command("clear-url", "Remove the saved API URL (revert to env var / default).");
        command.SetAction(pr =>
        {
            var cfg = CliConfig.Load();
            cfg.ApiUrl = null;
            cfg.Save();
            Console.WriteLine("Cleared saved API URL.");
            return 0;
        });
        return command;
    }

    private static Command BuildConfigSetKeyCommand()
    {
        var keyArg = new Argument<string>("key") { Description = "Function key, sent as the x-functions-key header. Precedence: $SPOTIFYER_API_KEY > saved config." };
        var command = new Command("set-key", "Save the Function API key to the config file (plain text; rotate with 'az functionapp keys').");
        command.Arguments.Add(keyArg);
        command.SetAction(pr =>
        {
            var key = pr.GetValue(keyArg)!.Trim();
            if (key.Length == 0)
            {
                ConsoleOutput.Error("Provide a non-empty key (az functionapp keys list --query functionKeys.default).");
                return 1;
            }
            var cfg = CliConfig.Load();
            cfg.ApiKey = key;
            cfg.Save();
            Console.WriteLine($"Saved API key: {Mask(key)}");
            Console.WriteLine($"Config file:   {CliConfig.FilePath}");
            if (Environment.GetEnvironmentVariable("SPOTIFYER_API_KEY") is not null)
                ConsoleOutput.Warn("Note: SPOTIFYER_API_KEY is set and overrides the saved key for this session.");
            return 0;
        });
        return command;
    }

    private static Command BuildConfigClearKeyCommand()
    {
        var command = new Command("clear-key", "Remove the saved API key (revert to env var / none).");
        command.SetAction(pr =>
        {
            var cfg = CliConfig.Load();
            cfg.ApiKey = null;
            cfg.Save();
            Console.WriteLine("Cleared saved API key.");
            return 0;
        });
        return command;
    }

    private static void PrintParseSummary(GdprParseSummary s)
    {
        Console.WriteLine($"Files processed:   {s.FilesProcessed}");
        Console.WriteLine($"Records read:      {s.RecordsRead}");
        Console.WriteLine($"Skipped podcasts:  {s.PodcastsSkipped}");
        Console.WriteLine($"Skipped no-artist: {s.NoArtistSkipped}");
        if (s.MalformedSkipped > 0)
            Console.WriteLine($"Skipped malformed: {s.MalformedSkipped}");
    }
}