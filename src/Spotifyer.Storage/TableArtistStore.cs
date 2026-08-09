using Azure;
using Azure.Data.Tables;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;
using Spotifyer.Storage.Entities;

namespace Spotifyer.Storage;

/// <summary>Artists in a single "artist" partition, keyed by normalized name_key.</summary>
public sealed class TableArtistStore(TableServiceClient service) : IArtistStore
{
    public const string Partition = "artist";
    private readonly TableClient _table = service.GetTableClient(TableNames.Artists);

    public async Task<bool> UpsertAsync(string? spotifyId, string name, string nameKey, string playedAtUtc, CancellationToken ct)
    {
        var existing = await _table.GetEntityIfExistsAsync<ArtistEntity>(Partition, nameKey, cancellationToken: ct);
        if (existing.HasValue)
        {
            var e = existing.Value!;
            var changed = false;
            if (string.Compare(playedAtUtc, e.FirstSeenUtc, StringComparison.Ordinal) < 0) { e.FirstSeenUtc = playedAtUtc; changed = true; }
            if (string.IsNullOrEmpty(e.SpotifyId) && !string.IsNullOrEmpty(spotifyId)) { e.SpotifyId = spotifyId; changed = true; }
            if (!string.Equals(e.Name, name, StringComparison.Ordinal)) { e.Name = name; changed = true; }
            if (changed)
                await _table.UpdateEntityAsync(e, e.ETag, TableUpdateMode.Replace, ct);
            return false;
        }

        var entity = new ArtistEntity { PartitionKey = Partition, RowKey = nameKey, SpotifyId = spotifyId, Name = name, FirstSeenUtc = playedAtUtc };
        try
        {
            await _table.AddEntityAsync(entity, ct);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            // Lost a race; fold into the now-existing row.
            await UpsertAsync(spotifyId, name, nameKey, playedAtUtc, ct);
            return false;
        }
    }

    public async Task<IReadOnlyList<Artist>> FirstSeenBetweenAsync(string fromUtc, string? toUtc, int? limit, CancellationToken ct)
    {
        var filter = $"PartitionKey eq '{Partition}' and FirstSeenUtc ge '{Odata(fromUtc)}'";
        if (toUtc is not null)
            filter += $" and FirstSeenUtc lt '{Odata(toUtc)}'";

        var rows = new List<Artist>();
        await foreach (var e in _table.QueryAsync<ArtistEntity>(filter, cancellationToken: ct))
            rows.Add(ToArtist(e));

        rows.Sort((a, b) => string.Compare(a.FirstSeenUtc, b.FirstSeenUtc, StringComparison.Ordinal));
        return limit is int n ? rows.Take(n).ToList() : rows;
    }

    public async Task<Artist?> GetByNameKeyAsync(string nameKey, CancellationToken ct)
    {
        var existing = await _table.GetEntityIfExistsAsync<ArtistEntity>(Partition, nameKey, cancellationToken: ct);
        return existing.HasValue ? ToArtist(existing.Value!) : null;
    }

    public async Task<IReadOnlyList<Artist>> GetAllAsync(CancellationToken ct)
    {
        var rows = new List<Artist>();
        await foreach (var e in _table.QueryAsync<ArtistEntity>($"PartitionKey eq '{Partition}'", cancellationToken: ct))
            rows.Add(ToArtist(e));
        return rows;
    }

    public async Task<IReadOnlyList<Artist>> GetPendingGenreEnrichmentAsync(int? limit, bool includeEmptyEnriched, CancellationToken ct)
    {
        // Client-side filter: OData can't express "property missing" (GenresUpdatedUtc == null),
        // and the artists partition is only a few thousand rows.
        var pending = new List<Artist>();
        await foreach (var e in _table.QueryAsync<ArtistEntity>($"PartitionKey eq '{Partition}'", cancellationToken: ct))
        {
            var neverEnriched = e.GenresUpdatedUtc is null;
            var emptyEnriched = includeEmptyEnriched && string.IsNullOrEmpty(e.Genres);
            if (!neverEnriched && !emptyEnriched)
                continue;
            pending.Add(ToArtist(e));
            if (limit is int n && pending.Count >= n)
                break;
        }
        return pending;
    }

    public async Task ApplyGenresAsync(string nameKey, IReadOnlyList<string> genres, string updatedUtc, CancellationToken ct)
    {
        var existing = await _table.GetEntityIfExistsAsync<ArtistEntity>(Partition, nameKey, cancellationToken: ct);
        if (!existing.HasValue)
            return;

        var e = existing.Value!;
        e.Genres = string.Join('|', genres);
        e.GenresUpdatedUtc = updatedUtc;
        await _table.UpdateEntityAsync(e, e.ETag, TableUpdateMode.Replace, ct);
    }

    private static Artist ToArtist(ArtistEntity e) => new()
    {
        SpotifyId = e.SpotifyId,
        Name = e.Name,
        NameKey = e.RowKey,
        FirstSeenUtc = e.FirstSeenUtc,
        Genres = string.IsNullOrEmpty(e.Genres) ? [] : [.. e.Genres.Split('|')],
        GenresUpdatedUtc = e.GenresUpdatedUtc,
    };

    public async Task<long> CountAsync(CancellationToken ct)
    {
        long count = 0;
        await foreach (var _ in _table.QueryAsync<ArtistEntity>($"PartitionKey eq '{Partition}'", select: new[] { "RowKey" }, cancellationToken: ct))
            count++;
        return count;
    }

    internal static string Odata(string value) => value.Replace("'", "''");
}