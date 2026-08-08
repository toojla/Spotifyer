using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Spotify;

namespace Spotifyer.Core.Enrichment;

public sealed record EnrichmentSummary(int Candidates, int Updated, int WithGenres, int WithoutGenres);

/// <summary>
/// Backfills Spotify genres onto artists that have a Spotify id but no enrichment watermark
/// yet. Runs inside the Function only (single-writer invariant). Zero-genre results still get
/// a watermark so they leave the pending set instead of being refetched every run.
/// </summary>
public sealed class GenreEnrichmentService(ISpotifyGateway gateway, IArtistStore artists)
{
    private const int BatchSize = 50;   // Spotify's several-artists limit

    public async Task<EnrichmentSummary> EnrichAsync(int? maxArtists, CancellationToken ct)
    {
        var pending = await artists.GetPendingGenreEnrichmentAsync(maxArtists, ct);
        var updated = 0;
        var withGenres = 0;
        var withoutGenres = 0;

        foreach (var chunk in pending.Chunk(BatchSize))
        {
            ct.ThrowIfCancellationRequested();
            var results = await gateway.GetArtistsGenresAsync(chunk.Select(a => a.SpotifyId!).ToList(), ct);
            var genresById = results.ToDictionary(r => r.SpotifyId, r => r.Genres);
            var nowUtc = TimeWindow.ToUtcIso(DateTimeOffset.UtcNow);

            foreach (var artist in chunk)
            {
                // Ids missing from the response (artists Spotify deleted) are recorded as
                // zero-genre so they leave the pending set too.
                var genres = genresById.TryGetValue(artist.SpotifyId!, out var g) ? g : Array.Empty<string>();
                await artists.ApplyGenresAsync(artist.NameKey, genres, nowUtc, ct);
                updated++;
                if (genres.Count > 0) withGenres++; else withoutGenres++;
            }
        }

        return new EnrichmentSummary(pending.Count, updated, withGenres, withoutGenres);
    }
}
