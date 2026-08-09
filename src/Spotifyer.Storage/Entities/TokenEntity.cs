using Azure;
using Azure.Data.Tables;

namespace Spotifyer.Storage.Entities;

public sealed class TokenEntity : ITableEntity
{
    public string PartitionKey { get; set; } = "spotify";
    public string RowKey { get; set; } = "me";
    public string ClientId { get; set; } = "";
    public string TokenJson { get; set; } = "";            // serialized PKCETokenResponse
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }
}