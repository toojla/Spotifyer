using Spotifyer.Core.Ingest;

namespace Spotifyer.Tests;

/// <summary>Bundles the four fakes + a ready PlayIngestor for tests.</summary>
public sealed class InMemoryStores
{
    public InMemoryArtistStore Artists { get; } = new();
    public InMemoryPlayStore Plays { get; } = new();
    public InMemorySyncStateStore SyncState { get; } = new();
    public InMemoryStatsStore Stats { get; } = new();

    public PlayIngestor Ingestor() => new(Artists, Plays, Stats);
}