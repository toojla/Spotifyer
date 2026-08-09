using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;

namespace Spotifyer.Tests;

public sealed class InMemoryStatsStore : IStatsStore
{
    private readonly DbStats _stats = new();

    public Task<DbStats> GetAsync(CancellationToken ct) => Task.FromResult(_stats);

    public Task ApplyAsync(IReadOnlyCollection<Play> insertedPlays, int newArtists, CancellationToken ct)
    {
        _stats.ArtistCount += newArtists;
        foreach (var p in insertedPlays)
        {
            _stats.PlayCount++;
            if (p.Source == PlaySource.Api) _stats.ApiPlayCount++; else _stats.GdprPlayCount++;
            if (_stats.EarliestPlayUtc is null || string.Compare(p.PlayedAtUtc, _stats.EarliestPlayUtc, StringComparison.Ordinal) < 0)
                _stats.EarliestPlayUtc = p.PlayedAtUtc;
            if (_stats.LatestPlayUtc is null || string.Compare(p.PlayedAtUtc, _stats.LatestPlayUtc, StringComparison.Ordinal) > 0)
                _stats.LatestPlayUtc = p.PlayedAtUtc;
        }
        return Task.CompletedTask;
    }
}