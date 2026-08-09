using Azure;
using Azure.Data.Tables;

namespace Spotifyer.Storage.Entities;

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