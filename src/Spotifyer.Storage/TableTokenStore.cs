using Azure.Data.Tables;
using SpotifyAPI.Web;
using Spotifyer.Core.Abstractions;
using System.Text.Json;
using Spotifyer.Storage.Entities;

namespace Spotifyer.Storage;

/// <summary>Stores the Spotify token (serialized PKCETokenResponse) so the headless Function can refresh it.</summary>
public sealed class TableTokenStore(TableServiceClient service) : ITokenStore
{
    private const string Pk = "spotify";
    private const string Rk = "me";
    private readonly TableClient _table = service.GetTableClient(TableNames.Tokens);

    public async Task SaveAsync(string clientId, PKCETokenResponse token, CancellationToken ct)
    {
        var entity = new TokenEntity
        {
            PartitionKey = Pk,
            RowKey = Rk,
            ClientId = clientId,
            TokenJson = JsonSerializer.Serialize(token),
        };
        await _table.UpsertEntityAsync(entity, TableUpdateMode.Replace, ct);
    }

    public async Task<StoredToken?> LoadAsync(CancellationToken ct)
    {
        var result = await _table.GetEntityIfExistsAsync<TokenEntity>(Pk, Rk, cancellationToken: ct);
        if (!result.HasValue)
            return null;

        var e = result.Value!;
        var token = JsonSerializer.Deserialize<PKCETokenResponse>(e.TokenJson);
        if (token is null)
            return null;

        return new StoredToken { ClientId = e.ClientId, Token = token };
    }

    public async Task<bool> ExistsAsync(CancellationToken ct)
    {
        var result = await _table.GetEntityIfExistsAsync<TokenEntity>(Pk, Rk, select: new[] { "RowKey" }, cancellationToken: ct);
        return result.HasValue;
    }
}