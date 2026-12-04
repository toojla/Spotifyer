using SpotifyAPI.Web;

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

    /// <summary>
    /// False once the refresh token is gone: the Function can no longer refresh headlessly, so the
    /// token is as good as absent until the next 'spotifyer login'.
    /// </summary>
    public bool CanRefresh => !string.IsNullOrEmpty(Token.RefreshToken);
}