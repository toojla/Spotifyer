using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Enrichment;

/// <summary>
/// MusicBrainz-backed genres. Two requests per artist (name search -> genre lookup), paced to
/// MusicBrainz's 1 request/second policy (instance-wide, and a meaningful User-Agent is set at
/// registration - both are conditions of their free API).
/// </summary>
public sealed class MusicBrainzGenreSource(HttpClient http, TimeSpan? minInterval = null) : IGenreSource
{
    private const int MaxGenres = 5;
    private static readonly SemaphoreSlim Throttle = new(1, 1);
    private static DateTimeOffset _lastRequest = DateTimeOffset.MinValue;
    private readonly TimeSpan _minInterval = minInterval ?? TimeSpan.FromSeconds(1.1);

    public async Task<IReadOnlyList<string>> GetGenresAsync(Artist artist, CancellationToken ct)
    {
        var lucene = $"artist:\"{artist.Name.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
        var search = await GetAsync<SearchResponse>($"ws/2/artist?query={Uri.EscapeDataString(lucene)}&fmt=json&limit=1", ct);
        var best = search?.Artists?.FirstOrDefault();
        if (best?.Id is null || !IsMatch(artist, best))
            return [];

        var detail = await GetAsync<ArtistDetail>($"ws/2/artist/{best.Id}?inc=genres&fmt=json", ct);
        return (detail?.Genres ?? [])
            .Where(g => !string.IsNullOrWhiteSpace(g.Name))
            .OrderByDescending(g => g.Count)
            .Take(MaxGenres)
            .Select(g => g.Name!)
            .ToList();
    }

    // Wrong genres are worse than none. Accept only a near-perfect search score, or a strong
    // score whose canonical name normalizes to the same name key we store.
    private static bool IsMatch(Artist artist, FoundArtist best) =>
        best.Score >= 98 || (best.Score >= 90 && Keys.NameKey(best.Name) == artist.NameKey);

    private async Task<T?> GetAsync<T>(string path, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            await PaceAsync(ct);
            var response = await http.GetAsync(path, ct);
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable && attempt < 4)
            {
                // MusicBrainz 503s under load ("server busy") - honor Retry-After when present.
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
                await Task.Delay(wait, ct);
                continue;
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(ct);
        }
    }

    private async Task PaceAsync(CancellationToken ct)
    {
        await Throttle.WaitAsync(ct);
        try
        {
            var wait = _lastRequest + _minInterval - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, ct);
            _lastRequest = DateTimeOffset.UtcNow;
        }
        finally
        {
            Throttle.Release();
        }
    }

    private sealed class SearchResponse
    {
        [JsonPropertyName("artists")] public List<FoundArtist>? Artists { get; set; }
    }

    private sealed class FoundArtist
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("score")] public int Score { get; set; }
    }

    private sealed class ArtistDetail
    {
        [JsonPropertyName("genres")] public List<GenreTag>? Genres { get; set; }
    }

    private sealed class GenreTag
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("count")] public int Count { get; set; }
    }
}
