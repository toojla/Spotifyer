using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Auth;
using Spotifyer.Core.Contracts;
using Spotifyer.Core.Ingest;
using Spotifyer.Core.Spotify;

namespace Spotifyer.Functions.Functions;

/// <summary>Scheduled (timer) + on-demand (HTTP) sync. Both run the shared SyncService.</summary>
public sealed class SyncFunctions(
    SpotifyClientFactory clientFactory,
    PlayIngestor ingestor,
    ISyncStateStore syncState,
    ILogger<SyncFunctions> logger)
{
    private async Task<SyncSummary> RunAsync(int? maxPages, CancellationToken ct)
    {
        var client = await clientFactory.CreateAsync(ct);
        var gateway = new SpotifyGateway(client, logger);
        var sync = new SyncService(gateway, ingestor, syncState);
        return await sync.SyncAsync(maxPages, ct);
    }

    [Function("Sync")]
    public async Task<IActionResult> Sync(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "sync")] HttpRequest req,
        CancellationToken ct)
    {
        try
        {
            var s = await RunAsync(maxPages: null, ct);
            return new OkObjectResult(new SyncResponse { Pages = s.Pages, Inserted = s.Inserted, Deduped = s.Deduped, CursorMs = s.CursorMs });
        }
        catch (NotAuthenticatedException ex)
        {
            return new ObjectResult(ex.Message) { StatusCode = StatusCodes.Status409Conflict };
        }
        catch (SpotifyAPI.Web.APIException ex)
        {
            logger.LogError(ex, "Spotify rejected the sync request.");
            return new ObjectResult($"Spotify rejected the request: {ex.Message}. If this persists, the stored token may be invalid - run 'spotifyer login' again.")
            { StatusCode = StatusCodes.Status409Conflict };
        }
    }

    // Mon, Thu & Sat at 06:00 UTC (Sat splits the old Thu->Mon gap, the window most likely to
    // overflow Spotify's ~50-play buffer). Six-field NCRONTAB: {sec} {min} {hour} {day} {month} {day-of-week}.
    [Function("SyncTimer")]
    public async Task SyncTimer([TimerTrigger("0 0 6 * * 1,4,6")] TimerInfo timer, CancellationToken ct)
    {
        try
        {
            var s = await RunAsync(maxPages: null, ct);
            logger.LogInformation("Scheduled sync complete: {Inserted} inserted, {Deduped} deduped.", s.Inserted, s.Deduped);
        }
        catch (NotAuthenticatedException ex)
        {
            logger.LogWarning("Scheduled sync skipped: {Reason}", ex.Message);
        }
        catch (SpotifyAPI.Web.APIException ex)
        {
            logger.LogError(ex, "Scheduled sync failed against the Spotify API - if this persists, run 'spotifyer login' again.");
        }
    }
}