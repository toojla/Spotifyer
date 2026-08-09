using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Abstractions;

/// <summary>O(1) aggregate counters maintained on the ingest path (single writer = the Function).</summary>
public interface IStatsStore
{
    Task<DbStats> GetAsync(CancellationToken ct);

    Task ApplyAsync(IReadOnlyCollection<Play> insertedPlays, int newArtists, CancellationToken ct);
}