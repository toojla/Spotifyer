using System.Text.Json;

namespace Spotifyer.Cli;

/// <summary>
/// Persistent CLI settings stored at %APPDATA%\Spotifyer\config.json (the platform equivalent
/// elsewhere). Holds the saved API base URL and, optionally, the Function API key (plain text —
/// the file is user-profile-scoped, same trust level as an env var). Resolution orders are
/// documented on the --api-url option and 'config set-key' command in CommandFactory.
/// </summary>
public sealed class CliConfig
{
    public string? ApiUrl { get; set; }

    public string? ApiKey { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static string DirectoryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spotifyer");

    public static string FilePath => Path.Combine(DirectoryPath, "config.json");

    public static CliConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<CliConfig>(File.ReadAllText(FilePath), JsonOptions) ?? new CliConfig();
        }
        catch
        {
            // Unreadable/corrupt config -> behave as if empty rather than crashing every command.
        }
        return new CliConfig();
    }

    public void Save()
    {
        Directory.CreateDirectory(DirectoryPath);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
    }
}