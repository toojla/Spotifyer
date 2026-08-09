using Spotifyer.Core.Abstractions;

namespace Spotifyer.Tests;

public sealed class InMemorySyncStateStore : ISyncStateStore
{
    private SyncState? _state;
    public Task<SyncState?> GetAsync(CancellationToken ct) => Task.FromResult(_state);
    public Task SaveAsync(SyncState state, CancellationToken ct) { _state = state; return Task.CompletedTask; }
}