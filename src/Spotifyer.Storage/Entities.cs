using Azure;
using Azure.Data.Tables;

namespace Spotifyer.Storage;

public sealed class PlayEntity : ITableEntity
{
    public string PartitionKey { get; set; } = default!;   // UTC year, e.g. "2025"
    public string RowKey { get; set; } = default!;         // natural key
    public string PlayedAtUtc { get; set; } = "";
    public string ArtistNameKey { get; set; } = "";
    public string ArtistName { get; set; } = "";
    public string? SpotifyArtistId { get; set; }
    public string? TrackName { get; set; }
    public string? TrackUri { get; set; }
    public string? AlbumName { get; set; }
    public long? MsPlayed { get; set; }
    public string Source { get; set; } = "";               // "api" | "gdpr"
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }
}

public sealed class ArtistEntity : ITableEntity
{
    public string PartitionKey { get; set; } = "artist";
    public string RowKey { get; set; } = default!;         // name key
    public string? SpotifyId { get; set; }
    public string Name { get; set; } = "";
    public string FirstSeenUtc { get; set; } = "";

    /// <summary>Pipe-joined Spotify genres ("psych rock|neo-psychedelia"); Tables have no arrays.</summary>
    public string? Genres { get; set; }

    /// <summary>
    /// Enrichment watermark: null = never enriched; set with empty Genres = Spotify returned
    /// none (so zero-genre artists aren't refetched every run).
    /// </summary>
    public string? GenresUpdatedUtc { get; set; }

    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }
}

public sealed class SyncStateEntity : ITableEntity
{
    public string PartitionKey { get; set; } = "sync";
    public string RowKey { get; set; } = "api";
    public long? LastAfterMs { get; set; }
    public string? LastPlayedUtc { get; set; }
    public string? LastRunUtc { get; set; }
    public string? PrevRunUtc { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }
}

public sealed class TokenEntity : ITableEntity
{
    public string PartitionKey { get; set; } = "spotify";
    public string RowKey { get; set; } = "me";
    public string ClientId { get; set; } = "";
    public string TokenJson { get; set; } = "";            // serialized PKCETokenResponse
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }
}

public sealed class StatsEntity : ITableEntity
{
    public string PartitionKey { get; set; } = "meta";
    public string RowKey { get; set; } = "stats";
    public long ArtistCount { get; set; }
    public long PlayCount { get; set; }
    public long ApiPlayCount { get; set; }
    public long GdprPlayCount { get; set; }
    public string? EarliestPlayUtc { get; set; }
    public string? LatestPlayUtc { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }
}