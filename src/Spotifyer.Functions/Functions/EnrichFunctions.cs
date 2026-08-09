using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Contracts;
using Spotifyer.Core.Enrichment;

namespace Spotifyer.Functions.Functions;

/// <summary>
/// On-demand genre backfill from MusicBrainz (name-matched; needs no Spotify token).
/// </summary>
public sealed class EnrichFunctions(
    IGenreSource genreSource,
    IArtistStore artists,
    ILogger<EnrichFunctions> logger)
{
    [Function("Enrich")]
    public async Task<IActionResult> Enrich(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "enrich")] HttpRequest req,
        CancellationToken ct)
    {
        try
        {
            // MusicBrainz allows ~1 request/second and each artist costs two requests, so each
            // run stays small enough to finish inside Azure's HTTP response window; the CLI
            // loops rounds until Remaining hits 0.
            var max = int.TryParse(req.Query["max"], out var n) ? n : 50;
            var refresh = string.Equals(req.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);

            var service = new GenreEnrichmentService(genreSource, artists);
            var summary = await service.EnrichAsync(max, refresh, ct);
            logger.LogInformation("Genre enrichment: {Updated}/{Candidates} processed ({WithGenres} matched genres).",
                summary.Updated, summary.Candidates, summary.WithGenres);

            var remaining = (await artists.GetPendingGenreEnrichmentAsync(null, includeEmptyEnriched: false, ct)).Count;
            var all = await artists.GetAllAsync(ct);
            var enriched = all.Count(a => a.Genres.Count > 0);
            return new OkObjectResult(new EnrichResponse
            {
                Candidates = summary.Candidates,
                Updated = summary.Updated,
                WithGenres = summary.WithGenres,
                WithoutGenres = summary.WithoutGenres,
                Remaining = remaining,
                ArtistsTotal = all.Count,
                ArtistsEnriched = enriched,
                CoveragePercent = all.Count == 0 ? 0 : Math.Round(100.0 * enriched / all.Count, 1),
            });
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "MusicBrainz request failed during enrichment.");
            return new ObjectResult($"MusicBrainz request failed: {ex.Message}. Progress so far is saved - run 'spotifyer enrich' again.")
            { StatusCode = StatusCodes.Status502BadGateway };
        }
    }
}