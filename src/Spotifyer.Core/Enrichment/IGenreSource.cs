using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Enrichment;

/// <summary>
/// Where genre labels come from. Spotify's artist `genres` field returns empty arrays for
/// 2026-era apps, so the production source is MusicBrainz - matched by NAME, which also
/// covers GDPR-only artists that never got a Spotify id.
/// </summary>
public interface IGenreSource
{
    /// <summary>Genres for one artist; empty when no confident match exists (never guesses).</summary>
    Task<IReadOnlyList<string>> GetGenresAsync(Artist artist, CancellationToken ct);
}
