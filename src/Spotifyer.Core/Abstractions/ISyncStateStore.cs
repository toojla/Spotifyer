namespace Spotifyer.Core.Abstractions;

public interface ISyncStateStore
{
    Task<SyncState?> GetAsync(CancellationToken ct);

    Task SaveAsync(SyncState state, CancellationToken ct);
}