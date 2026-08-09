using Azure.Data.Tables;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;
using Spotifyer.Storage.Entities;

namespace Spotifyer.Storage;

/// <summary>
/// Maintains O(1) aggregate counters via read-modify-write. Safe because every write goes through
/// the Function's ingest path (single writer); see plan's single-writer note.
/// </summary>
public sealed class TableStatsStore(TableServiceClient service) : IStatsStore
{
    private const string Pk = "meta";
    private const string Rk = "stats";
    private readonly TableClient _table = service.GetTableClient(TableNames.Meta);

    public async Task<DbStats> GetAsync(CancellationToken ct)
    {
        var result = await _table.GetEntityIfExistsAsync<StatsEntity>(Pk, Rk, cancellationToken: ct);
        if (!result.HasValue)
            return new DbStats();

        var e = result.Value!;
        return new DbStats
        {
            ArtistCount = e.ArtistCount,
            PlayCount = e.PlayCount,
            ApiPlayCount = e.ApiPlayCount,
            GdprPlayCount = e.GdprPlayCount,
            EarliestPlayUtc = e.EarliestPlayUtc,
            LatestPlayUtc = e.LatestPlayUtc,
        };
    }

    public async Task ApplyAsync(IReadOnlyCollection<Play> insertedPlays, int newArtists, CancellationToken ct)
    {
        if (insertedPlays.Count == 0 && newArtists == 0)
            return;

        var result = await _table.GetEntityIfExistsAsync<StatsEntity>(Pk, Rk, cancellationToken: ct);
        var e = result.HasValue ? result.Value! : new StatsEntity { PartitionKey = Pk, RowKey = Rk };

        e.ArtistCount += newArtists;
        foreach (var p in insertedPlays)
        {
            e.PlayCount++;
            if (p.Source == PlaySource.Api) e.ApiPlayCount++; else e.GdprPlayCount++;
            if (e.EarliestPlayUtc is null || string.Compare(p.PlayedAtUtc, e.EarliestPlayUtc, StringComparison.Ordinal) < 0)
                e.EarliestPlayUtc = p.PlayedAtUtc;
            if (e.LatestPlayUtc is null || string.Compare(p.PlayedAtUtc, e.LatestPlayUtc, StringComparison.Ordinal) > 0)
                e.LatestPlayUtc = p.PlayedAtUtc;
        }

        await _table.UpsertEntityAsync(e, TableUpdateMode.Replace, ct);
    }
}