using Azure;
using Azure.Data.Tables;

namespace Spotifyer.Storage.Entities;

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