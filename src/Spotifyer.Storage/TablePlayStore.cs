using Azure;
using Azure.Data.Tables;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;
using Spotifyer.Storage.Entities;

namespace Spotifyer.Storage;

/// <summary>Plays partitioned by UTC year, keyed by natural key (dedup via 409).</summary>
public sealed class TablePlayStore(TableServiceClient service) : IPlayStore
{
    private readonly TableClient _table = service.GetTableClient(TableNames.Plays);

    public async Task<bool> TryInsertAsync(Play play, string naturalKey, CancellationToken ct)
    {
        var entity = new PlayEntity
        {
            PartitionKey = YearOf(play.PlayedAtUtc),
            RowKey = naturalKey,
            PlayedAtUtc = play.PlayedAtUtc,
            ArtistNameKey = Keys.NameKey(play.ArtistName),
            ArtistName = play.ArtistName,
            SpotifyArtistId = play.SpotifyArtistId,
            TrackName = play.TrackName,
            TrackUri = play.TrackUri,
            AlbumName = play.AlbumName,
            MsPlayed = play.MsPlayed,
            Source = play.Source.ToDbValue(),
        };

        try
        {
            await _table.AddEntityAsync(entity, ct);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            return false;   // already present -> deduped
        }
    }

    public async Task<IReadOnlyList<ArtistRanking>> TopArtistsAsync(int year, int? month, bool byMinutes, int limit, CancellationToken ct)
    {
        var filter = $"PartitionKey eq '{year}'";
        if (month is int m)
        {
            // Still one partition scan; the range only trims what comes back. Whole-second ISO
            // strings sort chronologically, so the string comparison is a time comparison.
            var (start, end) = TimeWindow.ForMonthUtc(year, m);
            filter += $" and PlayedAtUtc ge '{start}' and PlayedAtUtc lt '{end}'";
        }

        var groups = new Dictionary<string, (string Name, long Plays, long Ms, string FirstSeen, long Api)>();

        await foreach (var e in _table.QueryAsync<PlayEntity>(filter, cancellationToken: ct))
        {
            var key = e.ArtistNameKey;
            if (!groups.TryGetValue(key, out var g))
                g = (e.ArtistName, 0, 0, e.PlayedAtUtc, 0);

            g.Plays++;
            g.Ms += e.MsPlayed ?? 0;
            if (string.Compare(e.PlayedAtUtc, g.FirstSeen, StringComparison.Ordinal) < 0) g.FirstSeen = e.PlayedAtUtc;
            if (e.Source == "api") g.Api++;
            if (string.IsNullOrEmpty(g.Name)) g.Name = e.ArtistName;
            groups[key] = g;
        }

        return groups.Values
            .Select(g => new ArtistRanking { Name = g.Name, PlayCount = g.Plays, TotalMs = g.Ms, FirstSeenUtc = g.FirstSeen, ApiPlayCount = g.Api })
            .OrderByDescending(r => byMinutes ? r.TotalMs : r.PlayCount)
            .ThenByDescending(r => byMinutes ? r.PlayCount : r.TotalMs)
            .Take(limit)
            .ToList();
    }

    public async Task<IReadOnlyList<Play>> GetYearAsync(int year, CancellationToken ct)
    {
        var plays = new List<Play>();
        await foreach (var e in _table.QueryAsync<PlayEntity>($"PartitionKey eq '{year}'", cancellationToken: ct))
            plays.Add(ToPlay(e));
        return plays;
    }

    private static Play ToPlay(PlayEntity e) => new()
    {
        PlayedAtUtc = e.PlayedAtUtc,
        SpotifyArtistId = e.SpotifyArtistId,
        ArtistName = e.ArtistName,
        TrackName = e.TrackName,
        TrackUri = e.TrackUri,
        AlbumName = e.AlbumName,
        MsPlayed = e.MsPlayed,
        Source = e.Source == "api" ? PlaySource.Api : PlaySource.Gdpr,
    };

    private static string YearOf(string playedAtUtc) => playedAtUtc.Length >= 4 ? playedAtUtc[..4] : "0000";
}