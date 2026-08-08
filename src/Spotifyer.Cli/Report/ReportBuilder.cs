using System.Reflection;
using System.Text.Json;
using Spotifyer.Core.Contracts;

namespace Spotifyer.Cli.Report;

/// <summary>Everything the report template renders, serialized into the page as window.__DATA__.</summary>
public sealed class ReportData
{
    public int Year { get; set; }
    public string GeneratedAtUtc { get; set; } = "";
    public WrappedResponse Wrapped { get; set; } = new();
    public TopResponse TopArtists { get; set; } = new();
    public TopTracksResponse TopTracks { get; set; } = new();
    public TopGenresResponse TopGenres { get; set; } = new();
    public ClockResponse Clock { get; set; } = new();
    public MilestonesResponse Milestones { get; set; } = new();
}

/// <summary>
/// Builds the self-contained HTML report: fetches the analytics DTOs over the existing
/// ApiClient (the key stays in the header - never in a URL) and injects them into the
/// embedded template. Pure fetch + string replace; no server-side rendering.
/// </summary>
public static class ReportBuilder
{
    private const string DataToken = "/*__SPOTIFYER_DATA__*/null";

    public static async Task<ReportData> FetchAsync(ApiClient api, int year, CancellationToken ct)
    {
        var data = new ReportData
        {
            Year = year,
            GeneratedAtUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'"),
            Wrapped = await GetRequiredAsync<WrappedResponse>(api, $"api/wrapped?year={year}", ct),
            TopArtists = await GetRequiredAsync<TopResponse>(api, $"api/top?year={year}&by=plays&limit=10", ct),
            TopTracks = await GetRequiredAsync<TopTracksResponse>(api, $"api/top-tracks?year={year}&by=plays&limit=10", ct),
            TopGenres = await GetRequiredAsync<TopGenresResponse>(api, $"api/top-genres?year={year}&by=plays&limit=10", ct),
            Clock = await GetRequiredAsync<ClockResponse>(api, $"api/clock?year={year}", ct),
            Milestones = await GetRequiredAsync<MilestonesResponse>(api, "api/milestones", ct),
        };
        return data;
    }

    /// <summary>Injects the data into the embedded template. Separated from fetching for testability.</summary>
    public static string Build(ReportData data)
    {
        var template = ReadTemplate();
        // System.Text.Json's default encoder escapes '<' and '>', so the JSON can never
        // break out of the <script> block (no "</script>" injection via artist names).
        var json = JsonSerializer.Serialize(data, OutputRenderer.JsonOptions);
        return template.Replace(DataToken, json);
    }

    private static string ReadTemplate()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("Spotifyer.Cli.Report.ReportTemplate.html")
            ?? throw new InvalidOperationException("Embedded report template not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static async Task<T> GetRequiredAsync<T>(ApiClient api, string path, CancellationToken ct) =>
        await api.GetAsync<T>(path, ct)
        ?? throw new InvalidOperationException($"No response from the API for {path}.");
}
