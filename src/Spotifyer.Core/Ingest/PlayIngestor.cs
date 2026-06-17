using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Ingest;

/// <summary>
/// The per-play write path shared by the GDPR import endpoint and the API sync: upsert the artist
/// (reconciling sources), try-insert the play (dedup by natural key), then update aggregate stats.
/// Storage-agnostic — runs against any IArtistStore/IPlayStore/IStatsStore.
/// </summary>
public sealed class PlayIngestor(IArtistStore artists, IPlayStore plays, IStatsStore stats)
{
    public async Task<IngestResult> IngestBatchAsync(IEnumerable<Play> batch, CancellationToken ct)
    {
        var inserted = new List<Play>();
        var deduped = 0;
        var newArtists = 0;

        foreach (var play in batch)
        {
            ct.ThrowIfCancellationRequested();
            var nameKey = Keys.NameKey(play.ArtistName);

            if (await artists.UpsertAsync(play.SpotifyArtistId, play.ArtistName, nameKey, play.PlayedAtUtc, ct))
                newArtists++;

            var naturalKey = Keys.NaturalKey(play.PlayedAtUtc, play.TrackUri, play.TrackName, nameKey);
            if (await plays.TryInsertAsync(play, naturalKey, ct))
                inserted.Add(play);
            else
                deduped++;
        }

        await stats.ApplyAsync(inserted, newArtists, ct);
        return new IngestResult(inserted.Count, deduped);
    }
}
