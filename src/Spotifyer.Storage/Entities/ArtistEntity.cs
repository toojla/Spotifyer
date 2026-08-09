using Azure;
using Azure.Data.Tables;

namespace Spotifyer.Storage.Entities;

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