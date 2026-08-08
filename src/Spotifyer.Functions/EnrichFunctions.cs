using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Auth;
using Spotifyer.Core.Contracts;
using Spotifyer.Core.Enrichment;
using Spotifyer.Core.Spotify;

namespace Spotifyer.Functions;

/// <summary>On-demand genre backfill. Mirrors the SyncFunctions composition pattern.</summary>
public sealed class EnrichFunctions(
    SpotifyClientFactory clientFactory,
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
            // Each run is capped: genre lookups cost one Spotify call per artist (the batch
            // endpoint was removed), and an unbounded run could outlive Azure's ~230s HTTP
            // response window. The CLI loops runs until Remaining hits 0.
            var max = int.TryParse(req.Query["max"], out var n) ? n : 200;
            var client = await clientFactory.CreateAsync(ct);
            var gateway = new SpotifyGateway(client, logger);
            var service = new GenreEnrichmentService(gateway, artists);
            var summary = await service.EnrichAsync(max, ct);
            logger.LogInformation("Genre enrichment: {Updated}/{Candidates} updated ({WithGenres} with genres).",
                summary.Updated, summary.Candidates, summary.WithGenres);

            var remaining = (await artists.GetPendingGenreEnrichmentAsync(null, ct)).Count;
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
                ArtistsWithSpotifyId = all.Count(a => !string.IsNullOrEmpty(a.SpotifyId)),
                ArtistsEnriched = enriched,
                CoveragePercent = all.Count == 0 ? 0 : Math.Round(100.0 * enriched / all.Count, 1),
            });
        }
        catch (NotAuthenticatedException ex)
        {
            return new ObjectResult(ex.Message) { StatusCode = StatusCodes.Status409Conflict };
        }
        catch (SpotifyAPI.Web.APIException ex)
        {
            logger.LogError(ex, "Spotify rejected the enrichment request.");
            return new ObjectResult($"Spotify rejected the request: {ex.Message}. If this persists, the stored token may be invalid - run 'spotifyer login' again.")
            { StatusCode = StatusCodes.Status409Conflict };
        }
    }
}
