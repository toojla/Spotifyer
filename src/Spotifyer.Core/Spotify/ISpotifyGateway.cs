using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Spotify;

/// <summary>One page of recently-played plays plus the cursor to advance from.</summary>
public sealed record RecentlyPlayedPage(IReadOnlyList<Play> Plays, long? MaxPlayedAtMs);

/// <summary>Genres Spotify reports for one artist id.</summary>
public sealed record ArtistGenreInfo(string SpotifyId, IReadOnlyList<string> Genres);

/// <summary>
/// Thin, mockable boundary over the Spotify endpoints we use. Keeps the API client out of the
/// sync/enrichment logic so the algorithms can be unit-tested with canned responses.
/// </summary>
public interface ISpotifyGateway
{
    /// <summary>Fetch up to 50 plays newer than <paramref name="afterUnixMs"/> (null = most recent).</summary>
    Task<RecentlyPlayedPage> GetRecentlyPlayedAsync(long? afterUnixMs, CancellationToken ct);

    /// <summary>
    /// Genres for up to 50 artist ids per call (callers chunk). Costs one Spotify request per
    /// id — the batch endpoint was removed — so callers also bound the total per run.
    /// Ids Spotify no longer knows are simply absent from the result.
    /// </summary>
    Task<IReadOnlyList<ArtistGenreInfo>> GetArtistsGenresAsync(IReadOnlyList<string> spotifyIds, CancellationToken ct);
}