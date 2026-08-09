using Azure;
using Azure.Data.Tables;

namespace Spotifyer.Storage.Entities;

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