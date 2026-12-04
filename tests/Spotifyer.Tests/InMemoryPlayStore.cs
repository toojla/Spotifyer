using System.Globalization;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Analytics;
using Spotifyer.Core.Domain;

namespace Spotifyer.Tests;

/// <summary>In-memory IPlayStore: dedup by natural key, aggregate by UTC year.</summary>
public sealed class InMemoryPlayStore : IPlayStore
{
    private readonly Dictionary<string, Play> _byNaturalKey = new();

    public Task<bool> TryInsertAsync(Play play, string naturalKey, CancellationToken ct)
        => Task.FromResult(_byNaturalKey.TryAdd(naturalKey, play));

    public Task<IReadOnlyList<ArtistRanking>> TopArtistsAsync(int year, int? month, bool byMinutes, int limit, CancellationToken ct)
    {
        var ranked = _byNaturalKey.Values
            .Where(p => int.Parse(p.PlayedAtUtc[..4], CultureInfo.InvariantCulture) == year)
            .Where(p => month is null || Aggregations.MonthOf(p) == month)
            .GroupBy(p => Keys.NameKey(p.ArtistName))
            .Select(g => new ArtistRanking
            {
                Name = g.First().ArtistName,
                PlayCount = g.Count(),
                TotalMs = g.Sum(p => p.MsPlayed ?? 0),
                FirstSeenUtc = g.Min(p => p.PlayedAtUtc)!,
                ApiPlayCount = g.Count(p => p.Source == PlaySource.Api),
            })
            .OrderByDescending(r => byMinutes ? r.TotalMs : r.PlayCount)
            .ThenByDescending(r => byMinutes ? r.PlayCount : r.TotalMs)
            .Take(limit);
        return Task.FromResult<IReadOnlyList<ArtistRanking>>(ranked.ToList());
    }

    public Task<IReadOnlyList<Play>> GetYearAsync(int year, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Play>>(_byNaturalKey.Values
            .Where(p => int.Parse(p.PlayedAtUtc[..4], CultureInfo.InvariantCulture) == year)
            .ToList());
}