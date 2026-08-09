using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;

namespace Spotifyer.Tests;

/// <summary>In-memory IArtistStore mirroring the Table model (artists keyed by name_key).</summary>
public sealed class InMemoryArtistStore : IArtistStore
{
    private sealed class Row
    {
        public string? SpotifyId;
        public string Name = "";
        public string FirstSeenUtc = "";
        public List<string> Genres = [];
        public string? GenresUpdatedUtc;
    }

    private readonly Dictionary<string, Row> _byNameKey = new();

    private static Artist ToArtist(string nameKey, Row row) => new()
    {
        SpotifyId = row.SpotifyId,
        Name = row.Name,
        NameKey = nameKey,
        FirstSeenUtc = row.FirstSeenUtc,
        Genres = [.. row.Genres],
        GenresUpdatedUtc = row.GenresUpdatedUtc,
    };

    public Task<bool> UpsertAsync(string? spotifyId, string name, string nameKey, string playedAtUtc, CancellationToken ct)
    {
        if (_byNameKey.TryGetValue(nameKey, out var row))
        {
            if (string.Compare(playedAtUtc, row.FirstSeenUtc, StringComparison.Ordinal) < 0)
                row.FirstSeenUtc = playedAtUtc;
            if (string.IsNullOrEmpty(row.SpotifyId) && !string.IsNullOrEmpty(spotifyId))
                row.SpotifyId = spotifyId;
            row.Name = name;
            return Task.FromResult(false);
        }

        _byNameKey[nameKey] = new Row { SpotifyId = spotifyId, Name = name, FirstSeenUtc = playedAtUtc };
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<Artist>> FirstSeenBetweenAsync(string fromUtc, string? toUtc, int? limit, CancellationToken ct)
    {
        var query = _byNameKey
            .Where(kv => string.Compare(kv.Value.FirstSeenUtc, fromUtc, StringComparison.Ordinal) >= 0
                         && (toUtc is null || string.Compare(kv.Value.FirstSeenUtc, toUtc, StringComparison.Ordinal) < 0))
            .OrderBy(kv => kv.Value.FirstSeenUtc, StringComparer.Ordinal)
            .Select(kv => ToArtist(kv.Key, kv.Value));
        if (limit is int n)
            query = query.Take(n).Select(a => a);
        return Task.FromResult<IReadOnlyList<Artist>>(query.ToList());
    }

    public Task<long> CountAsync(CancellationToken ct) => Task.FromResult((long)_byNameKey.Count);

    public Task<Artist?> GetByNameKeyAsync(string nameKey, CancellationToken ct) =>
        Task.FromResult(_byNameKey.TryGetValue(nameKey, out var row) ? ToArtist(nameKey, row) : null);

    public Task<IReadOnlyList<Artist>> GetAllAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Artist>>(_byNameKey.Select(kv => ToArtist(kv.Key, kv.Value)).ToList());

    public Task<IReadOnlyList<Artist>> GetPendingGenreEnrichmentAsync(int? limit, bool includeEmptyEnriched, CancellationToken ct)
    {
        var pending = _byNameKey
            .Where(kv => kv.Value.GenresUpdatedUtc is null || (includeEmptyEnriched && kv.Value.Genres.Count == 0))
            .Select(kv => ToArtist(kv.Key, kv.Value));
        if (limit is int n)
            pending = pending.Take(n);
        return Task.FromResult<IReadOnlyList<Artist>>(pending.ToList());
    }

    public Task ApplyGenresAsync(string nameKey, IReadOnlyList<string> genres, string updatedUtc, CancellationToken ct)
    {
        if (_byNameKey.TryGetValue(nameKey, out var row))
        {
            row.Genres = [.. genres];
            row.GenresUpdatedUtc = updatedUtc;
        }
        return Task.CompletedTask;
    }
}