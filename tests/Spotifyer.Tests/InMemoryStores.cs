using System.Globalization;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Ingest;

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

/// <summary>In-memory IPlayStore: dedup by natural key, aggregate by UTC year.</summary>
public sealed class InMemoryPlayStore : IPlayStore
{
    private readonly Dictionary<string, Play> _byNaturalKey = new();

    public Task<bool> TryInsertAsync(Play play, string naturalKey, CancellationToken ct)
        => Task.FromResult(_byNaturalKey.TryAdd(naturalKey, play));

    public Task<IReadOnlyList<ArtistRanking>> TopArtistsAsync(int year, bool byMinutes, int limit, CancellationToken ct)
    {
        var ranked = _byNaturalKey.Values
            .Where(p => int.Parse(p.PlayedAtUtc[..4], CultureInfo.InvariantCulture) == year)
            .GroupBy(p => Keys.NameKey(p.ArtistName))
            .Select(g => new ArtistRanking
            {
                Name = g.First().ArtistName,
                PlayCount = g.Count(),
                TotalMs = g.Sum(p => p.MsPlayed ?? 0),
                FirstSeenUtc = g.Min(p => p.PlayedAtUtc)!,
                ApiPlayCount = g.Count(p => p.Source == PlaySource.Api),
            })
            .OrderByDescending(r => byMinutes ? r.TotalMs : r.PlayCount)
            .ThenByDescending(r => byMinutes ? r.PlayCount : r.TotalMs)
            .Take(limit);
        return Task.FromResult<IReadOnlyList<ArtistRanking>>(ranked.ToList());
    }

    public Task<IReadOnlyList<Play>> GetYearAsync(int year, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Play>>(_byNaturalKey.Values
            .Where(p => int.Parse(p.PlayedAtUtc[..4], CultureInfo.InvariantCulture) == year)
            .ToList());
}

public sealed class InMemoryTokenStore : ITokenStore
{
    public StoredToken? Stored { get; set; }
    public int Saves { get; private set; }

    public Task SaveAsync(string clientId, SpotifyAPI.Web.PKCETokenResponse token, CancellationToken ct)
    {
        Stored = new StoredToken { ClientId = clientId, Token = token };
        Saves++;
        return Task.CompletedTask;
    }

    public Task<StoredToken?> LoadAsync(CancellationToken ct) => Task.FromResult(Stored);

    public Task<bool> ExistsAsync(CancellationToken ct) => Task.FromResult(Stored is not null);
}

public sealed class InMemorySyncStateStore : ISyncStateStore
{
    private SyncState? _state;
    public Task<SyncState?> GetAsync(CancellationToken ct) => Task.FromResult(_state);
    public Task SaveAsync(SyncState state, CancellationToken ct) { _state = state; return Task.CompletedTask; }
}

public sealed class InMemoryStatsStore : IStatsStore
{
    private readonly DbStats _stats = new();

    public Task<DbStats> GetAsync(CancellationToken ct) => Task.FromResult(_stats);

    public Task ApplyAsync(IReadOnlyCollection<Play> insertedPlays, int newArtists, CancellationToken ct)
    {
        _stats.ArtistCount += newArtists;
        foreach (var p in insertedPlays)
        {
            _stats.PlayCount++;
            if (p.Source == PlaySource.Api) _stats.ApiPlayCount++; else _stats.GdprPlayCount++;
            if (_stats.EarliestPlayUtc is null || string.Compare(p.PlayedAtUtc, _stats.EarliestPlayUtc, StringComparison.Ordinal) < 0)
                _stats.EarliestPlayUtc = p.PlayedAtUtc;
            if (_stats.LatestPlayUtc is null || string.Compare(p.PlayedAtUtc, _stats.LatestPlayUtc, StringComparison.Ordinal) > 0)
                _stats.LatestPlayUtc = p.PlayedAtUtc;
        }
        return Task.CompletedTask;
    }
}

/// <summary>Bundles the four fakes + a ready PlayIngestor for tests.</summary>
public sealed class InMemoryStores
{
    public InMemoryArtistStore Artists { get; } = new();
    public InMemoryPlayStore Plays { get; } = new();
    public InMemorySyncStateStore SyncState { get; } = new();
    public InMemoryStatsStore Stats { get; } = new();

    public PlayIngestor Ingestor() => new(Artists, Plays, Stats);
}
