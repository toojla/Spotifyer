using System.CommandLine;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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

    // Shared, recursive: output format for query commands (mutating commands ignore it).
    private static readonly Option<OutputFormat> FormatOption = new("--format")
    {
        Description = "Output format for query commands: table (default), json, or csv.",
        DefaultValueFactory = _ => OutputFormat.Table,
        Recursive = true,
    };

    private const string MinutesApproxNote =
        "\nNote: minutes for API-sourced plays use track duration, not actual listened time. Imported (GDPR) years are exact.";

    private static readonly string[] MonthNames =
        ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private static readonly string[] DayNames = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    /// <summary>Entry point used by Program.cs: parse and run the command tree.</summary>
    public static Task<int> RunAsync(string[] args) =>
        CreateRootCommand().Parse(args).InvokeAsync();

    public static RootCommand CreateRootCommand()
    {
        var root = new RootCommand("Spotifyer - thin client for the Spotifyer Function API.");
        root.Options.Add(ApiUrlOption);
        root.Options.Add(FormatOption);
        root.Subcommands.Add(BuildLoginCommand());
        root.Subcommands.Add(BuildSyncCommand());
        root.Subcommands.Add(BuildImportCommand());
        root.Subcommands.Add(BuildNewArtistsCommand());
        root.Subcommands.Add(BuildTopCommand());
        root.Subcommands.Add(BuildTopTracksCommand());
        root.Subcommands.Add(BuildTopGenresCommand());
        root.Subcommands.Add(BuildEnrichCommand());
        root.Subcommands.Add(BuildWrappedCommand());
        root.Subcommands.Add(BuildArtistCommand());
        root.Subcommands.Add(BuildCompareCommand());
        root.Subcommands.Add(BuildForgottenCommand());
        root.Subcommands.Add(BuildClockCommand());
        root.Subcommands.Add(BuildHistoryCommand());
        root.Subcommands.Add(BuildMilestonesCommand());
        root.Subcommands.Add(BuildExportCommand());
        root.Subcommands.Add(BuildReportCommand());
        root.Subcommands.Add(BuildStatusCommand());
        root.Subcommands.Add(BuildConfigCommand());
        return root;
    }

    private static ApiClient Api(ParseResult pr) =>
        new(pr.GetValue(ApiUrlOption)!, ResolveApiKey());

    private static OutputFormat GetFormat(ParseResult pr) => pr.GetValue(FormatOption);

    /// <summary>Proportional ASCII bar for quick in-terminal charts.</summary>
    private static string Bar(long value, long max, int width = 30) =>
        max <= 0 ? "" : new string('#', (int)Math.Round((double)value / max * width));

    // --month for the ranking commands. Validated here so a typo fails at parse time instead of
    // round-tripping to the Function's 400. Reads the raw token on purpose: calling
    // GetValueOrDefault inside a validator swallows the parser's own "not an int" error.
    private static Option<int?> CreateMonthOption()
    {
        var option = new Option<int?>("--month") { Description = "Calendar month 1-12 (UTC) within --year. Omit for the whole year." };
        option.Validators.Add(result =>
        {
            if (result.Tokens is [var token]
                && int.TryParse(token.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var month)
                && month is < 1 or > 12)
                result.AddError("--month must be between 1 and 12.");
        });
        return option;
    }

    /// <summary>"2025", or "March 2025" for a month - the period label in ranking headings.</summary>
    private static string Period(int year, int? month) =>
        month is int m
            ? $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m)} {year}"
            : year.ToString(CultureInfo.InvariantCulture);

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
            catch (TaskCanceledException)
            {
                ConsoleOutput.Error("The request timed out. Long operations save progress server-side - re-running usually resumes where it left off.");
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
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp, r => [new TableView(
                r.Heading,
                ["#", "Artist", "First seen"],
                r.Artists.Select((a, i) => new[] { (i + 1).ToString(), a.Name, a.FirstSeenUtc.Length >= 10 ? a.FirstSeenUtc[..10] : a.FirstSeenUtc }).ToList(),
                Footnote: $"\n{r.Artists.Count} artist(s).",
                EmptyMessage: "  (none)")]);
            return 0;
        });
        return command;
    }

    private static Command BuildTopCommand()
    {
        var yearOption = new Option<int?>("--year") { Description = "Calendar year (UTC). Defaults to the current year." };
        var monthOption = CreateMonthOption();
        var byOption = new Option<string>("--by") { Description = "Rank by 'plays' or 'minutes'.", DefaultValueFactory = _ => "plays" };
        var limitOption = new Option<int>("--limit") { Description = "Number of artists to show.", DefaultValueFactory = _ => 10 };
        var command = new Command("top", "Show your most-played artists for a year, or one month of it.");
        command.Options.Add(yearOption);
        command.Options.Add(monthOption);
        command.Options.Add(byOption);
        command.Options.Add(limitOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var by = (pr.GetValue(byOption) ?? "plays").ToLowerInvariant();
            var query = new List<string> { $"by={by}", $"limit={pr.GetValue(limitOption)}" };
            if (pr.GetValue(yearOption) is int y) query.Add($"year={y}");
            if (pr.GetValue(monthOption) is int m) query.Add($"month={m}");

            var resp = await Api(pr).GetAsync<TopResponse>($"api/top?{string.Join("&", query)}", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp, r => [new TableView(
                $"Top artists in {Period(r.Year, r.Month)} (by {r.By})",
                ["#", "Artist", "Plays", "Minutes"],
                r.Artists.Select((a, i) => new[] { (i + 1).ToString(), a.Name, a.PlayCount.ToString(), a.Minutes.ToString() }).ToList(),
                WarnFootnote: r.MinutesApproxWarning ? MinutesApproxNote : null,
                EmptyMessage: "  (no plays found)")]);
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
            OutputRenderer.Render(GetFormat(pr), s,
                r => [new TableView(null, ["Metric", "Value"],
                [
                    ["Artists", r.ArtistCount.ToString()],
                    ["Plays", r.PlayCount.ToString()],
                    ["ApiPlays", r.ApiPlayCount.ToString()],
                    ["GdprPlays", r.GdprPlayCount.ToString()],
                    ["EarliestPlayUtc", r.EarliestPlayUtc ?? ""],
                    ["LatestPlayUtc", r.LatestPlayUtc ?? ""],
                    ["LastRunUtc", r.LastRunUtc ?? ""],
                    ["LoggedIn", r.LoggedIn.ToString()],
                    ["TokenExpired", r.TokenExpired.ToString()],
                    ["GenreMatchedArtists", r.GenreMatchedArtists.ToString()],
                    ["GenreCheckedArtists", r.GenreCheckedArtists.ToString()],
                    ["GenrePendingArtists", r.GenrePendingArtists.ToString()],
                ])],
                customTable: r =>
                {
                    Console.WriteLine($"Artists:        {r.ArtistCount}");
                    Console.WriteLine($"Plays:          {r.PlayCount}  (api: {r.ApiPlayCount}, gdpr: {r.GdprPlayCount})");
                    Console.WriteLine($"Coverage:       {r.EarliestPlayUtc ?? "-"}  ->  {r.LatestPlayUtc ?? "-"}");
                    Console.WriteLine($"Last sync:      {r.LastRunUtc ?? "never"}");
                    Console.WriteLine($"Genres:         {r.GenreMatchedArtists} artists matched  ({r.GenreCheckedArtists} checked, {r.GenrePendingArtists} pending{(r.GenrePendingArtists > 0 ? " - run 'spotifyer enrich'" : "")})");
                    Console.WriteLine($"Auth:           {(r.LoggedIn ? (r.TokenExpired ? "logged in (token expired - auto-refreshes)" : "logged in") : "not logged in (run 'spotifyer login')")}");
                    Console.WriteLine("\nNote: years are computed in UTC.");
                });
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

    private static Command BuildTopTracksCommand()
    {
        var yearOption = new Option<int?>("--year") { Description = "Calendar year (UTC). Defaults to the current year." };
        var monthOption = CreateMonthOption();
        var byOption = new Option<string>("--by") { Description = "Rank by 'plays' or 'minutes'.", DefaultValueFactory = _ => "plays" };
        var limitOption = new Option<int>("--limit") { Description = "Number of tracks to show.", DefaultValueFactory = _ => 10 };
        var command = new Command("top-tracks", "Show your most-played tracks for a year, or one month of it.");
        command.Options.Add(yearOption);
        command.Options.Add(monthOption);
        command.Options.Add(byOption);
        command.Options.Add(limitOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var by = (pr.GetValue(byOption) ?? "plays").ToLowerInvariant();
            var query = new List<string> { $"by={by}", $"limit={pr.GetValue(limitOption)}" };
            if (pr.GetValue(yearOption) is int y) query.Add($"year={y}");
            if (pr.GetValue(monthOption) is int m) query.Add($"month={m}");

            var resp = await Api(pr).GetAsync<TopTracksResponse>($"api/top-tracks?{string.Join("&", query)}", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp, r => [new TableView(
                $"Top tracks in {Period(r.Year, r.Month)} (by {r.By})",
                ["#", "Track", "Artist", "Plays", "Minutes"],
                r.Tracks.Select((t, i) => new[] { (i + 1).ToString(), t.Track, t.Artist, t.PlayCount.ToString(), t.Minutes.ToString() }).ToList(),
                WarnFootnote: r.MinutesApproxWarning ? MinutesApproxNote : null,
                EmptyMessage: "  (no plays found)")]);
            return 0;
        });
        return command;
    }

    private static Command BuildTopGenresCommand()
    {
        var yearOption = new Option<int?>("--year") { Description = "Calendar year (UTC). Defaults to the current year." };
        var monthOption = CreateMonthOption();
        var byOption = new Option<string>("--by") { Description = "Rank by 'plays' or 'minutes'.", DefaultValueFactory = _ => "plays" };
        var limitOption = new Option<int>("--limit") { Description = "Number of genres to show.", DefaultValueFactory = _ => 10 };
        var command = new Command("top-genres", "Show your most-played genres for a year, or one month of it (run 'enrich' first).");
        command.Options.Add(yearOption);
        command.Options.Add(monthOption);
        command.Options.Add(byOption);
        command.Options.Add(limitOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var by = (pr.GetValue(byOption) ?? "plays").ToLowerInvariant();
            var query = new List<string> { $"by={by}", $"limit={pr.GetValue(limitOption)}" };
            if (pr.GetValue(yearOption) is int y) query.Add($"year={y}");
            if (pr.GetValue(monthOption) is int m) query.Add($"month={m}");

            var resp = await Api(pr).GetAsync<TopGenresResponse>($"api/top-genres?{string.Join("&", query)}", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp, r => [new TableView(
                $"Top genres in {Period(r.Year, r.Month)} (by {r.By})",
                ["#", "Genre", "Plays", "Minutes", "Artists"],
                r.Genres.Select((g, i) => new[] { (i + 1).ToString(), g.Genre, g.PlayCount.ToString(), g.Minutes.ToString(), g.ArtistCount.ToString() }).ToList(),
                Footnote: $"\nCoverage: {r.CoveragePercent.ToString(CultureInfo.InvariantCulture)}% of {Period(r.Year, r.Month)}'s plays have genre data ({r.CoveredPlays}/{r.TotalPlays}). " +
                          "Plays count toward every genre of the artist, so genres overlap. Run 'spotifyer enrich' to grow coverage (name-matched via MusicBrainz).",
                WarnFootnote: r.MinutesApproxWarning ? MinutesApproxNote : null,
                EmptyMessage: "  (no genre data yet - run 'spotifyer enrich' first)")]);
            return 0;
        });
        return command;
    }

    private static Command BuildEnrichCommand()
    {
        var maxOption = new Option<int?>("--max") { Description = "Cap how many artists to enrich (default: keep running server-capped rounds until done)." };
        var refreshOption = new Option<bool>("--refresh") { Description = "Re-check artists that previously matched no genres (one capped round per invocation)." };
        var command = new Command("enrich", "Fetch genres from MusicBrainz for artists without genre data (matched by name; no login needed).");
        command.Options.Add(maxOption);
        command.Options.Add(refreshOption);
        SetApiAction(command, async (pr, ct) =>
        {
            // The server caps each run (MusicBrainz allows ~1 request/second, two per artist);
            // without --max or --refresh we loop rounds until nothing is pending.
            var api = Api(pr);
            var explicitMax = pr.GetValue(maxOption);
            var refresh = pr.GetValue(refreshOption);
            var query = new List<string>();
            if (explicitMax is int m) query.Add($"max={m}");
            if (refresh) query.Add("refresh=true");
            var qs = query.Count > 0 ? "?" + string.Join("&", query) : "";

            var totalUpdated = 0;
            var totalWith = 0;
            var totalWithout = 0;
            EnrichResponse? r;

            while (true)
            {
                var response = await api.PostRawAsync($"api/enrich{qs}", new { }, ct);
                if (!response.IsSuccessStatusCode)
                {
                    ConsoleOutput.Error(await response.Content.ReadAsStringAsync(ct));
                    return 1;
                }
                r = await response.Content.ReadFromJsonAsync<EnrichResponse>(ct);
                if (r is null) { ConsoleOutput.Error("No response from the API."); return 1; }

                totalUpdated += r.Updated;
                totalWith += r.WithGenres;
                totalWithout += r.WithoutGenres;
                if (r.Remaining > 0 && explicitMax is null && !refresh && r.Updated > 0)
                {
                    Console.WriteLine($"  enriched {totalUpdated} so far, {r.Remaining} to go...");
                    continue;
                }
                break;
            }

            Console.WriteLine($"Processed:      {totalUpdated}  (matched genres: {totalWith}, no match: {totalWithout})");
            if (r.Remaining > 0)
                Console.WriteLine($"Still pending:  {r.Remaining}  (run 'spotifyer enrich' again)");
            Console.WriteLine($"Genre coverage: {r.ArtistsEnriched}/{r.ArtistsTotal} artists ({r.CoveragePercent.ToString(CultureInfo.InvariantCulture)}%)");
            return 0;
        });
        return command;
    }

    private static Command BuildWrappedCommand()
    {
        var yearOption = new Option<int?>("--year") { Description = "Calendar year (UTC). Defaults to the current year." };
        var command = new Command("wrapped", "A year-in-review summary: totals, top artist/track, plays by month.");
        command.Options.Add(yearOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var qs = pr.GetValue(yearOption) is int y ? $"?year={y}" : "";
            var resp = await Api(pr).GetAsync<WrappedResponse>($"api/wrapped{qs}", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp,
                r =>
                [
                    new TableView($"Wrapped {r.Year}", ["Metric", "Value"],
                    [
                        ["TotalPlays", r.TotalPlays.ToString()],
                        ["TotalMinutes", r.TotalMinutes.ToString()],
                        ["DistinctArtists", r.DistinctArtists.ToString()],
                        ["DistinctTracks", r.DistinctTracks.ToString()],
                        ["NewArtists", r.NewArtistCount.ToString()],
                        ["TopArtist", r.TopArtist?.Name ?? ""],
                        ["TopTrack", r.TopTrack is null ? "" : $"{r.TopTrack.Track} - {r.TopTrack.Artist}"],
                        ["ApiPlays", r.ApiPlayCount.ToString()],
                        ["GdprPlays", r.GdprPlayCount.ToString()],
                        ["SkipRatePercent", r.SkipRatePercent?.ToString(CultureInfo.InvariantCulture) ?? ""],
                    ]),
                    new TableView("Plays by month", ["Month", "Plays"],
                        r.PlaysByMonth.Select((count, i) => new[] { MonthNames[i], count.ToString() }).ToList()),
                ],
                customTable: r =>
                {
                    Console.WriteLine($"Wrapped {r.Year}");
                    Console.WriteLine($"Total plays:      {r.TotalPlays}");
                    Console.WriteLine($"Total minutes:    {r.TotalMinutes}{(r.MinutesApproxWarning ? "  (approx - API plays use track duration)" : "")}");
                    Console.WriteLine($"Distinct artists: {r.DistinctArtists}  (new this year: {r.NewArtistCount})");
                    Console.WriteLine($"Distinct tracks:  {r.DistinctTracks}");
                    if (r.TopArtist is not null)
                        Console.WriteLine($"Top artist:       {r.TopArtist.Name}  ({r.TopArtist.PlayCount} plays, {r.TopArtist.Minutes} min)");
                    if (r.TopTrack is not null)
                        Console.WriteLine($"Top track:        {r.TopTrack.Track} - {r.TopTrack.Artist}  ({r.TopTrack.PlayCount} plays)");
                    Console.WriteLine($"Sources:          api {r.ApiPlayCount}, gdpr {r.GdprPlayCount}");
                    Console.WriteLine(r.SkipRatePercent is double rate
                        ? $"Skip rate:        {rate.ToString(CultureInfo.InvariantCulture)}% (of {r.SkipEligiblePlays} GDPR plays; API plays carry no listened-time)"
                        : "Skip rate:        n/a (no GDPR plays this year)");
                    Console.WriteLine();
                    var max = r.PlaysByMonth.Max();
                    ConsoleOutput.Table(["Month", "Plays", ""],
                        r.PlaysByMonth.Select((count, i) => new[] { MonthNames[i], count.ToString(), Bar(count, max) }).ToList());
                });
            return 0;
        });
        return command;
    }

    private static Command BuildArtistCommand()
    {
        var nameArg = new Argument<string>("name") { Description = "Artist name (matched case-insensitively; quote names with spaces)." };
        var command = new Command("artist", "Deep-dive one artist: first heard, plays per year, top tracks.");
        command.Arguments.Add(nameArg);
        SetApiAction(command, async (pr, ct) =>
        {
            var name = pr.GetValue(nameArg)!;
            var response = await Api(pr).GetRawAsync($"api/artist?name={Uri.EscapeDataString(name)}", ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                ConsoleOutput.Error($"No artist matching '{name}'. Names match after trim/lowercase; check 'spotifyer top --year <y>' for exact spellings.");
                return 1;
            }
            response.EnsureSuccessStatusCode();
            var resp = await response.Content.ReadFromJsonAsync<ArtistDetailResponse>(ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }

            OutputRenderer.Render(GetFormat(pr), resp,
                r =>
                [
                    new TableView($"Artist: {r.Name}", ["Metric", "Value"],
                    [
                        ["SpotifyId", r.SpotifyId ?? ""],
                        ["FirstSeenUtc", r.FirstSeenUtc],
                        ["Genres", string.Join("|", r.Genres)],
                        ["TotalPlays", r.TotalPlays.ToString()],
                        ["TotalMinutes", r.TotalMinutes.ToString()],
                    ]),
                    new TableView("Per year", ["Year", "Plays", "Minutes", "Api", "Gdpr"],
                        r.Years.Select(x => new[] { x.Year.ToString(), x.PlayCount.ToString(), x.Minutes.ToString(), x.ApiPlayCount.ToString(), x.GdprPlayCount.ToString() }).ToList()),
                    new TableView("Top tracks", ["#", "Track", "Plays", "Minutes"],
                        r.TopTracks.Select((t, i) => new[] { (i + 1).ToString(), t.Track, t.PlayCount.ToString(), t.Minutes.ToString() }).ToList()),
                ],
                customTable: r =>
                {
                    Console.WriteLine(r.Name);
                    Console.WriteLine($"First heard:   {(r.FirstSeenUtc.Length >= 10 ? r.FirstSeenUtc[..10] : r.FirstSeenUtc)}");
                    Console.WriteLine($"Spotify id:    {r.SpotifyId ?? "(none - GDPR only so far)"}");
                    Console.WriteLine($"Genres:        {(r.Genres.Count > 0 ? string.Join(", ", r.Genres) : "(none - run 'spotifyer enrich')")}");
                    Console.WriteLine($"Total plays:   {r.TotalPlays}");
                    Console.WriteLine($"Total minutes: {r.TotalMinutes}{(r.MinutesApproxWarning ? "  (approx - API plays use track duration)" : "")}");
                    Console.WriteLine();
                    var maxPlays = r.Years.Count > 0 ? r.Years.Max(x => x.PlayCount) : 0;
                    ConsoleOutput.Table(["Year", "Plays", "Minutes", ""],
                        r.Years.Select(x => new[] { x.Year.ToString(), x.PlayCount.ToString(), x.Minutes.ToString(), Bar(x.PlayCount, maxPlays) }).ToList());
                    Console.WriteLine();
                    Console.WriteLine("Top tracks");
                    ConsoleOutput.Table(["#", "Track", "Plays", "Minutes"],
                        r.TopTracks.Select((t, i) => new[] { (i + 1).ToString(), t.Track, t.PlayCount.ToString(), t.Minutes.ToString() }).ToList());
                });
            return 0;
        });
        return command;
    }

    private static Command BuildCompareCommand()
    {
        var yearAArg = new Argument<int>("yearA") { Description = "First year (UTC)." };
        var yearBArg = new Argument<int>("yearB") { Description = "Second year (UTC)." };
        var limitOption = new Option<int>("--limit") { Description = "Rows per section.", DefaultValueFactory = _ => 15 };
        var command = new Command("compare", "Compare two years: shared artists, discoveries, dropped artists.");
        command.Arguments.Add(yearAArg);
        command.Arguments.Add(yearBArg);
        command.Options.Add(limitOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var yearA = pr.GetValue(yearAArg);
            var yearB = pr.GetValue(yearBArg);
            var resp = await Api(pr).GetAsync<CompareResponse>(
                $"api/compare?yearA={yearA}&yearB={yearB}&limit={pr.GetValue(limitOption)}", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }

            OutputRenderer.Render(GetFormat(pr), resp,
                r =>
                [
                    new TableView($"Compare {r.A.Year} vs {r.B.Year}", ["Metric", r.A.Year.ToString(), r.B.Year.ToString()],
                    [
                        ["Plays", r.A.Plays.ToString(), r.B.Plays.ToString()],
                        ["Minutes", r.A.Minutes.ToString(), r.B.Minutes.ToString()],
                        ["DistinctArtists", r.A.DistinctArtists.ToString(), r.B.DistinctArtists.ToString()],
                        ["SharedArtists", r.SharedArtistCount.ToString(), r.SharedArtistCount.ToString()],
                    ]),
                    new TableView($"New in {r.B.Year}", ["#", "Artist", "Plays", "Minutes"], RankRows(r.NewInB)),
                    new TableView($"Dropped from {r.A.Year}", ["#", "Artist", "Plays", "Minutes"], RankRows(r.DroppedFromA)),
                    new TableView("Shared", ["#", "Artist", "Plays", "Minutes"], RankRows(r.Shared)),
                ],
                customTable: r =>
                {
                    Console.WriteLine($"Compare {r.A.Year} vs {r.B.Year}");
                    Console.WriteLine($"Plays:            {r.A.Plays} -> {r.B.Plays}  ({Delta(r.A.Plays, r.B.Plays)})");
                    Console.WriteLine($"Minutes:          {r.A.Minutes} -> {r.B.Minutes}  ({Delta(r.A.Minutes, r.B.Minutes)})");
                    Console.WriteLine($"Distinct artists: {r.A.DistinctArtists} -> {r.B.DistinctArtists}  (shared: {r.SharedArtistCount})");
                    Section($"New in {r.B.Year}", r.NewInB);
                    Section($"Dropped from {r.A.Year}", r.DroppedFromA);
                    Section("Shared", r.Shared);

                    static void Section(string caption, List<RankingDto> items)
                    {
                        Console.WriteLine();
                        Console.WriteLine(caption);
                        if (items.Count == 0) { Console.WriteLine("  (none)"); return; }
                        ConsoleOutput.Table(["#", "Artist", "Plays", "Minutes"], RankRows(items));
                    }
                });
            return 0;

            static string Delta(long a, long b) =>
                a == 0 ? "n/a" : $"{(b >= a ? "+" : "")}{Math.Round(100.0 * (b - a) / a, 1).ToString(CultureInfo.InvariantCulture)}%";
        });
        return command;
    }

    private static List<string[]> RankRows(List<RankingDto> items) =>
        items.Select((r, i) => new[] { (i + 1).ToString(), r.Name, r.PlayCount.ToString(), r.Minutes.ToString() }).ToList();

    private static Command BuildForgottenCommand()
    {
        var minPlaysOption = new Option<int>("--min-plays") { Description = "Minimum plays in the peak year to qualify.", DefaultValueFactory = _ => 25 };
        var limitOption = new Option<int>("--limit") { Description = "Number of artists to show.", DefaultValueFactory = _ => 20 };
        var command = new Command("forgotten", "Artists you once played heavily but haven't touched in over a year.");
        command.Options.Add(minPlaysOption);
        command.Options.Add(limitOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var resp = await Api(pr).GetAsync<ForgottenResponse>(
                $"api/forgotten?minPlays={pr.GetValue(minPlaysOption)}&limit={pr.GetValue(limitOption)}", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp, r => [new TableView(
                $"Forgotten favorites (>={r.MinPlays} plays in a year, nothing since {(r.CutoffUtc.Length >= 10 ? r.CutoffUtc[..10] : r.CutoffUtc)})",
                ["#", "Artist", "Peak year", "Peak plays", "Total plays", "Last played"],
                r.Artists.Select((a, i) => new[]
                {
                    (i + 1).ToString(), a.Name, a.PeakYear.ToString(), a.PeakYearPlays.ToString(), a.TotalPlays.ToString(),
                    a.LastPlayedUtc.Length >= 10 ? a.LastPlayedUtc[..10] : a.LastPlayedUtc,
                }).ToList(),
                EmptyMessage: "  (none - nothing qualifies, or everything is still in rotation)")]);
            return 0;
        });
        return command;
    }

    private static Command BuildClockCommand()
    {
        var yearOption = new Option<int?>("--year") { Description = "Calendar year (UTC). Defaults to the current year." };
        var command = new Command("clock", "When you listen: plays by hour of day and day of week (UTC).");
        command.Options.Add(yearOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var qs = pr.GetValue(yearOption) is int y ? $"?year={y}" : "";
            var resp = await Api(pr).GetAsync<ClockResponse>($"api/clock{qs}", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp,
                r =>
                [
                    new TableView($"Listening clock {r.Year} - by hour (UTC)", ["Hour", "Plays"],
                        r.ByHour.Select((count, h) => new[] { h.ToString("D2"), count.ToString() }).ToList()),
                    new TableView("By day of week", ["Day", "Plays"],
                        r.ByDayOfWeek.Select((count, d) => new[] { DayNames[d], count.ToString() }).ToList()),
                ],
                customTable: r =>
                {
                    Console.WriteLine($"Listening clock {r.Year}  ({r.TotalPlays} plays)");
                    Console.WriteLine();
                    var maxHour = r.ByHour.Max();
                    ConsoleOutput.Table(["Hour", "Plays", ""],
                        r.ByHour.Select((count, h) => new[] { h.ToString("D2"), count.ToString(), Bar(count, maxHour) }).ToList());
                    Console.WriteLine();
                    var maxDay = r.ByDayOfWeek.Max();
                    ConsoleOutput.Table(["Day", "Plays", ""],
                        r.ByDayOfWeek.Select((count, d) => new[] { DayNames[d], count.ToString(), Bar(count, maxDay) }).ToList());
                    ConsoleOutput.Warn("\nHours are UTC. GDPR timestamps mark end-of-play, so hours are approximate.");
                });
            return 0;
        });
        return command;
    }

    private static Command BuildHistoryCommand()
    {
        var limitOption = new Option<int>("--limit") { Description = "Number of plays to show (max 500).", DefaultValueFactory = _ => 20 };
        var command = new Command("history", "Show your most recent plays.");
        command.Options.Add(limitOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var resp = await Api(pr).GetAsync<HistoryResponse>($"api/history?limit={pr.GetValue(limitOption)}", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp, r => [new TableView(
                null,
                ["When (UTC)", "Artist", "Track", "Min", "Source"],
                r.Plays.Select(p => new[]
                {
                    FormatWhen(p.PlayedAtUtc), p.ArtistName, p.TrackName ?? "", (p.MsPlayed is long ms ? (ms / 60000).ToString() : ""), p.Source,
                }).ToList(),
                EmptyMessage: "  (no plays recorded yet)")]);
            return 0;
        });
        return command;

        static string FormatWhen(string playedAtUtc)
        {
            var s = playedAtUtc.Replace("T", " ").TrimEnd('Z');
            return s.Length >= 16 ? s[..16] : s;
        }
    }

    private static Command BuildMilestonesCommand()
    {
        var command = new Command("milestones", "Play-count milestones, data-span facts, and artist anniversaries.");
        SetApiAction(command, async (pr, ct) =>
        {
            var resp = await Api(pr).GetAsync<MilestonesResponse>("api/milestones", ct);
            if (resp is null) { ConsoleOutput.Error("No response from the API."); return 1; }
            OutputRenderer.Render(GetFormat(pr), resp,
                r =>
                [
                    new TableView("Milestones", ["Metric", "Value"],
                    [
                        ["PlayCount", r.PlayCount.ToString()],
                        ["LastMilestone", r.LastMilestone?.ToString() ?? ""],
                        ["NextMilestone", r.NextMilestone?.ToString() ?? ""],
                        ["PlaysToNextMilestone", r.PlaysToNextMilestone?.ToString() ?? ""],
                        ["YearsOfData", r.YearsOfData.ToString(CultureInfo.InvariantCulture)],
                        ["ArtistCount", r.ArtistCount.ToString()],
                    ]),
                    new TableView("Anniversaries (within a week)", ["Artist", "Years", "First heard"],
                        r.Anniversaries.Select(a => new[] { a.Name, a.Years.ToString(), a.FirstSeenUtc.Length >= 10 ? a.FirstSeenUtc[..10] : a.FirstSeenUtc }).ToList()),
                ],
                customTable: r =>
                {
                    Console.WriteLine($"Total plays:   {r.PlayCount}{(r.LastMilestone is long lastMilestone ? $"  (passed {lastMilestone.ToString("N0", CultureInfo.InvariantCulture)})" : "")}");
                    if (r.NextMilestone is long next)
                        Console.WriteLine($"Next up:       {next.ToString("N0", CultureInfo.InvariantCulture)}  ({r.PlaysToNextMilestone?.ToString("N0", CultureInfo.InvariantCulture)} plays to go)");
                    Console.WriteLine($"Data span:     {r.YearsOfData.ToString(CultureInfo.InvariantCulture)} years  ({Date(r.EarliestPlayUtc)} -> {Date(r.LatestPlayUtc)})");
                    Console.WriteLine($"Artists:       {r.ArtistCount}");
                    Console.WriteLine();
                    Console.WriteLine("Anniversaries (within a week)");
                    if (r.Anniversaries.Count == 0)
                        Console.WriteLine("  (none this week)");
                    else
                        ConsoleOutput.Table(["Artist", "Years", "First heard"],
                            r.Anniversaries.Select(a => new[] { a.Name, a.Years.ToString(), Date(a.FirstSeenUtc) }).ToList());

                    static string Date(string? iso) => iso is { Length: >= 10 } ? iso[..10] : iso ?? "-";
                });
            return 0;
        });
        return command;
    }

    private static Command BuildExportCommand()
    {
        var outputOption = new Option<string?>("--output") { Description = "Output file. Defaults to spotifyer-export-<date>.<ext> in the current directory." };
        var yearOption = new Option<int?>("--year") { Description = "Export a single year instead of everything." };
        var command = new Command("export", "Download all plays to a local JSON or CSV file (--format csv; json is the default).");
        command.Options.Add(outputOption);
        command.Options.Add(yearOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var api = Api(pr);
            var csv = GetFormat(pr) == OutputFormat.Csv;

            int firstYear, lastYear;
            if (pr.GetValue(yearOption) is int only)
            {
                firstYear = lastYear = only;
            }
            else
            {
                var status = await api.GetAsync<StatusResponse>("api/status", ct);
                if (status?.EarliestPlayUtc is null || status.LatestPlayUtc is null)
                {
                    ConsoleOutput.Error("No plays recorded yet - nothing to export.");
                    return 1;
                }
                firstYear = int.Parse(status.EarliestPlayUtc[..4]);
                lastYear = int.Parse(status.LatestPlayUtc[..4]);
            }

            var all = new List<PlayDto>();
            for (var year = firstYear; year <= lastYear; year++)
            {
                var resp = await api.GetAsync<ExportResponse>($"api/export?year={year}", ct);
                var count = resp?.Count ?? 0;
                if (count > 0)
                    all.AddRange(resp!.Plays);
                Console.WriteLine($"  {year}: {count} plays");
            }

            var path = pr.GetValue(outputOption)
                ?? $"spotifyer-export-{DateTime.UtcNow:yyyyMMdd}.{(csv ? "csv" : "json")}";
            if (csv)
            {
                var lines = new List<string> { OutputRenderer.CsvLine(["PlayedAtUtc", "ArtistName", "TrackName", "TrackUri", "AlbumName", "MsPlayed", "SpotifyArtistId", "Source"]) };
                lines.AddRange(all.Select(p => OutputRenderer.CsvLine(
                    [p.PlayedAtUtc, p.ArtistName, p.TrackName, p.TrackUri, p.AlbumName, p.MsPlayed?.ToString(), p.SpotifyArtistId, p.Source])));
                await File.WriteAllLinesAsync(path, lines, ct);
            }
            else
            {
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(all, OutputRenderer.JsonOptions), ct);
            }

            Console.WriteLine($"Wrote {all.Count} plays to {path}");
            return 0;
        });
        return command;
    }

    private static Command BuildReportCommand()
    {
        var yearOption = new Option<int?>("--year") { Description = "Calendar year (UTC). Defaults to the current year." };
        var outputOption = new Option<string?>("--output") { Description = "Output file. Defaults to spotifyer-report-<year>.html." };
        var command = new Command("report", "Generate a self-contained HTML year-in-review (charts, offline, shareable).");
        command.Options.Add(yearOption);
        command.Options.Add(outputOption);
        SetApiAction(command, async (pr, ct) =>
        {
            var year = pr.GetValue(yearOption) ?? TimeWindow.CurrentYearUtc();
            Console.WriteLine($"Fetching {year} analytics ...");
            var data = await Report.ReportBuilder.FetchAsync(Api(pr), year, ct);

            var path = pr.GetValue(outputOption) ?? $"spotifyer-report-{year}.html";
            await File.WriteAllTextAsync(path, Report.ReportBuilder.Build(data), ct);
            Console.WriteLine($"Wrote {path}  ({data.Wrapped.TotalPlays} plays, {data.TopArtists.Artists.Count} top artists, {data.TopGenres.Genres.Count} genres)");
            Console.WriteLine("Open it in any browser - the file is fully self-contained.");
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