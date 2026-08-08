namespace Spotifyer.Core.Domain;

public enum PlaySource
{
    Api,
    Gdpr,
}

public static class PlaySourceExtensions
{
    public static string ToDbValue(this PlaySource source) => source switch
    {
        PlaySource.Api => "api",
        PlaySource.Gdpr => "gdpr",
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };
}

/// <summary>
/// A distinct artist as stored locally. SpotifyId is null when only seen via the GDPR export.
/// Mutable + parameterless so Dapper maps columns by property name (handles NULL -> null).
/// </summary>
public sealed class Artist
{
    public long ArtistId { get; set; }
    public string? SpotifyId { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string FirstSeenUtc { get; set; } = "";

    /// <summary>Genres (empty until enriched; stored pipe-joined in Tables).</summary>
    public List<string> Genres { get; set; } = [];

    /// <summary>Enrichment watermark; null = never checked against the genre source.</summary>
    public string? GenresUpdatedUtc { get; set; }
}

/// <summary>A single listening event, normalized for cross-source dedup.</summary>
public sealed record Play
{
    public required string PlayedAtUtc { get; init; }   // ISO8601 UTC, whole-second
    public string? SpotifyArtistId { get; init; }       // null for GDPR imports
    public required string ArtistName { get; init; }
    public string? TrackName { get; init; }
    public string? TrackUri { get; init; }
    public string? AlbumName { get; init; }
    public long? MsPlayed { get; init; }
    public required PlaySource Source { get; init; }
}

/// <summary>An artist ranked by play count or minutes within a query window (Dapper read model).</summary>
public sealed class ArtistRanking
{
    public string Name { get; set; } = "";
    public long PlayCount { get; set; }
    public long TotalMs { get; set; }
    public string FirstSeenUtc { get; set; } = "";
    public long ApiPlayCount { get; set; }   // how many of PlayCount came from the API (ms_played is a proxy there)
}