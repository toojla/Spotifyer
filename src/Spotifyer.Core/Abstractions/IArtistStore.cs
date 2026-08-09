using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Abstractions;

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