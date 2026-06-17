using SpotifyAPI.Web;

namespace Spotifyer.Core.Contracts;

/// <summary>Shapes exchanged between the CLI and the Function HTTP endpoints (shared so they can't drift).</summary>

public sealed class TokenRequest
{
    public string ClientId { get; set; } = "";
    public PKCETokenResponse Token { get; set; } = default!;
}

public sealed class IngestResponse
{
    public int Inserted { get; set; }
    public int Deduped { get; set; }
    public int Total => Inserted + Deduped;
}

public sealed class StatusResponse
{
    public long ArtistCount { get; set; }
    public long PlayCount { get; set; }
    public long ApiPlayCount { get; set; }
    public long GdprPlayCount { get; set; }
    public string? EarliestPlayUtc { get; set; }
    public string? LatestPlayUtc { get; set; }
    public string? LastRunUtc { get; set; }
    public string? PrevRunUtc { get; set; }
    public long? LastAfterMs { get; set; }
    public bool LoggedIn { get; set; }
    public bool TokenExpired { get; set; }
}

public sealed class NewArtistDto
{
    public string Name { get; set; } = "";
    public string FirstSeenUtc { get; set; } = "";
}

public sealed class NewArtistsResponse
{
    public string Heading { get; set; } = "";
    public List<NewArtistDto> Artists { get; set; } = new();
}

public sealed class RankingDto
{
    public string Name { get; set; } = "";
    public long PlayCount { get; set; }
    public long Minutes { get; set; }
    public long ApiPlayCount { get; set; }
}

public sealed class TopResponse
{
    public int Year { get; set; }
    public string By { get; set; } = "plays";
    public bool MinutesApproxWarning { get; set; }
    public List<RankingDto> Artists { get; set; } = new();
}

public sealed class SyncResponse
{
    public int Pages { get; set; }
    public int Inserted { get; set; }
    public int Deduped { get; set; }
    public long? CursorMs { get; set; }
}