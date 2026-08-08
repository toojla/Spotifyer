using SpotifyAPI.Web;
using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Abstractions;

/// <summary>Recently-played cursor + run timestamps. Source is implied ("api").</summary>
public sealed class SyncState
{
    public long? LastAfterMs { get; set; }
    public string? LastPlayedUtc { get; set; }
    public string? LastRunUtc { get; set; }
    public string? PrevRunUtc { get; set; }
}

public sealed class DbStats
{
    public long ArtistCount { get; set; }
    public long PlayCount { get; set; }
    public long ApiPlayCount { get; set; }
    public long GdprPlayCount { get; set; }
    public string? EarliestPlayUtc { get; set; }
    public string? LatestPlayUtc { get; set; }
}

public sealed record IngestResult(int Inserted, int Deduped)
{
    public int Total => Inserted + Deduped;
}

/// <summary>Persisted Spotify token + the client id it belongs to.</summary>
public sealed class StoredToken
{
    public required string ClientId { get; set; }
    public required PKCETokenResponse Token { get; set; }
}

public interface IArtistStore
{
    /// <summary>Upsert an artist (reconciling name-only vs id-bearing). Returns true if newly created.</summary>
    Task<bool> UpsertAsync(string? spotifyId, string name, string nameKey, string playedAtUtc, CancellationToken ct);

    Task<IReadOnlyList<Artist>> FirstSeenBetweenAsync(string fromUtc, string? toUtc, int? limit, CancellationToken ct);

    Task<long> CountAsync(CancellationToken ct);

    /// <summary>Point-read one artist by its normalized name key; null when unknown.</summary>
    Task<Artist?> GetByNameKeyAsync(string nameKey, CancellationToken ct);

    /// <summary>All artists (single partition; a few thousand rows at personal scale).</summary>
    Task<IReadOnlyList<Artist>> GetAllAsync(CancellationToken ct);

    /// <summary>
    /// Artists with no genre-enrichment watermark yet (name-based matching - every artist
    /// qualifies). With <paramref name="includeEmptyEnriched"/>, previously checked artists
    /// that matched no genres are re-included (the 'enrich --refresh' path).
    /// </summary>
    Task<IReadOnlyList<Artist>> GetPendingGenreEnrichmentAsync(int? limit, bool includeEmptyEnriched, CancellationToken ct);

    /// <summary>Write genres + watermark onto one artist. Only ever called from the Function (single writer).</summary>
    Task ApplyGenresAsync(string nameKey, IReadOnlyList<string> genres, string updatedUtc, CancellationToken ct);
}

public interface IPlayStore
{
    /// <summary>Insert one play; returns false if it deduped (natural key already present).</summary>
    Task<bool> TryInsertAsync(Play play, string naturalKey, CancellationToken ct);

    Task<IReadOnlyList<ArtistRanking>> TopArtistsAsync(int year, bool byMinutes, int limit, CancellationToken ct);

    /// <summary>All plays in one UTC-year partition (tens of thousands of rows; in-memory is fine at personal scale).</summary>
    Task<IReadOnlyList<Play>> GetYearAsync(int year, CancellationToken ct);
}

public interface ISyncStateStore
{
    Task<SyncState?> GetAsync(CancellationToken ct);

    Task SaveAsync(SyncState state, CancellationToken ct);
}

public interface ITokenStore
{
    Task SaveAsync(string clientId, PKCETokenResponse token, CancellationToken ct);

    Task<StoredToken?> LoadAsync(CancellationToken ct);

    Task<bool> ExistsAsync(CancellationToken ct);
}

/// <summary>O(1) aggregate counters maintained on the ingest path (single writer = the Function).</summary>
public interface IStatsStore
{
    Task<DbStats> GetAsync(CancellationToken ct);

    Task ApplyAsync(IReadOnlyCollection<Play> insertedPlays, int newArtists, CancellationToken ct);
}