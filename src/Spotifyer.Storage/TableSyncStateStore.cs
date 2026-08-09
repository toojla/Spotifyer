using Azure.Data.Tables;
using Spotifyer.Core.Abstractions;
using Spotifyer.Storage.Entities;

namespace Spotifyer.Storage;

public sealed class TableSyncStateStore(TableServiceClient service) : ISyncStateStore
{
    private const string Pk = "sync";
    private const string Rk = "api";
    private readonly TableClient _table = service.GetTableClient(TableNames.SyncState);

    public async Task<SyncState?> GetAsync(CancellationToken ct)
    {
        var result = await _table.GetEntityIfExistsAsync<SyncStateEntity>(Pk, Rk, cancellationToken: ct);
        if (!result.HasValue)
            return null;

        var e = result.Value!;
        return new SyncState
        {
            LastAfterMs = e.LastAfterMs,
            LastPlayedUtc = e.LastPlayedUtc,
            LastRunUtc = e.LastRunUtc,
            PrevRunUtc = e.PrevRunUtc,
        };
    }

    public async Task SaveAsync(SyncState state, CancellationToken ct)
    {
        var entity = new SyncStateEntity
        {
            PartitionKey = Pk,
            RowKey = Rk,
            LastAfterMs = state.LastAfterMs,
            LastPlayedUtc = state.LastPlayedUtc,
            LastRunUtc = state.LastRunUtc,
            PrevRunUtc = state.PrevRunUtc,
        };
        await _table.UpsertEntityAsync(entity, TableUpdateMode.Replace, ct);
    }
}