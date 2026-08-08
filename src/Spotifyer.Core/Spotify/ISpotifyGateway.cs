using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Spotify;

/// <summary>One page of recently-played plays plus the cursor to advance from.</summary>
public sealed record RecentlyPlayedPage(IReadOnlyList<Play> Plays, long? MaxPlayedAtMs);

/// <summary>
/// Thin, mockable boundary over the Spotify endpoints we use. Keeps the API client out of the
/// sync logic so the algorithm can be unit-tested with canned pages. (Genre enrichment moved
/// to MusicBrainz - Spotify's genres field returns empty for 2026-era apps.)
/// </summary>
public interface ISpotifyGateway
{
    /// <summary>Fetch up to 50 plays newer than <paramref name="afterUnixMs"/> (null = most recent).</summary>
    Task<RecentlyPlayedPage> GetRecentlyPlayedAsync(long? afterUnixMs, CancellationToken ct);
}