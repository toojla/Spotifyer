using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Enrichment;

public sealed record EnrichmentSummary(int Candidates, int Updated, int WithGenres, int WithoutGenres);

/// <summary>
/// Backfills genres onto artists without an enrichment watermark (name-matched, so every
/// artist qualifies - not just Spotify-id bearers). Runs inside the Function only
/// (single-writer invariant). No-match results still get a watermark so they leave the
/// pending set; `refresh` re-checks previously unmatched artists.
/// </summary>
public sealed class GenreEnrichmentService(IGenreSource genres, IArtistStore artists)
{
    public async Task<EnrichmentSummary> EnrichAsync(int? maxArtists, bool refresh, CancellationToken ct)
    {
        var pending = await artists.GetPendingGenreEnrichmentAsync(maxArtists, refresh, ct);
        var updated = 0;
        var withGenres = 0;
        var withoutGenres = 0;

        foreach (var artist in pending)
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<string> found;
            try
            {
                found = await genres.GetGenresAsync(artist, ct);
            }
            catch (HttpRequestException)
            {
                break;   // source is struggling (MusicBrainz 503 storm) - keep partial progress; a later round retries
            }
            await artists.ApplyGenresAsync(artist.NameKey, found, TimeWindow.ToUtcIso(DateTimeOffset.UtcNow), ct);
            updated++;
            if (found.Count > 0) withGenres++; else withoutGenres++;
        }

        return new EnrichmentSummary(pending.Count, updated, withGenres, withoutGenres);
    }
}
