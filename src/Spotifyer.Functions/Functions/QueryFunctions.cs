using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Contracts;
using Spotifyer.Core.Domain;

namespace Spotifyer.Functions.Functions;

/// <summary>Read-only HTTP endpoints the CLI queries: status, new-artists, top.</summary>
public sealed class QueryFunctions(
    IStatsStore stats,
    ISyncStateStore syncState,
    ITokenStore tokens,
    IArtistStore artists,
    IPlayStore plays)
{
    [Function("Status")]
    public async Task<IActionResult> Status(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "status")] HttpRequest req,
        CancellationToken ct)
    {
        var stats1 = await stats.GetAsync(ct);
        var sync = await syncState.GetAsync(ct);
        var token = await tokens.LoadAsync(ct);

        // One artists-partition scan (a few thousand rows) for enrichment progress -
        // the play counters stay O(1) via the stats entity.
        var allArtists = await artists.GetAllAsync(ct);
        var checkedArtists = allArtists.Count(a => a.GenresUpdatedUtc is not null);

        return new OkObjectResult(new StatusResponse
        {
            ArtistCount = stats1.ArtistCount,
            PlayCount = stats1.PlayCount,
            ApiPlayCount = stats1.ApiPlayCount,
            GdprPlayCount = stats1.GdprPlayCount,
            EarliestPlayUtc = stats1.EarliestPlayUtc,
            LatestPlayUtc = stats1.LatestPlayUtc,
            LastRunUtc = sync?.LastRunUtc,
            PrevRunUtc = sync?.PrevRunUtc,
            LastAfterMs = sync?.LastAfterMs,
            LoggedIn = token?.CanRefresh ?? false,
            TokenExpired = token?.Token.IsExpired ?? false,
            GenreMatchedArtists = allArtists.Count(a => a.Genres.Count > 0),
            GenreCheckedArtists = checkedArtists,
            GenrePendingArtists = allArtists.Count - checkedArtists,
        });
    }

    [Function("NewArtists")]
    public async Task<IActionResult> NewArtists(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "new-artists")] HttpRequest req,
        CancellationToken ct)
    {
        var limit = TryInt(req.Query["limit"]);
        var sinceLastSync = string.Equals(req.Query["sinceLastSync"], "true", StringComparison.OrdinalIgnoreCase);

        string heading;
        IReadOnlyList<Artist> artists1;

        if (sinceLastSync)
        {
            var sync = await syncState.GetAsync(ct);
            if (sync is null)
                return new OkObjectResult(new NewArtistsResponse { Heading = "No sync has run yet." });
            var floor = sync.PrevRunUtc ?? "0001-01-01T00:00:00Z";
            artists1 = await artists.FirstSeenBetweenAsync(floor, null, limit, ct);
            heading = $"New artists since previous sync ({sync.PrevRunUtc ?? "beginning"})";
        }
        else
        {
            var year = TryInt(req.Query["year"]) ?? TimeWindow.CurrentYearUtc();
            var (start, end) = TimeWindow.ForYearUtc(year);
            artists1 = await artists.FirstSeenBetweenAsync(start, end, limit, ct);
            heading = $"New artists in {year} (UTC)";
        }

        return new OkObjectResult(new NewArtistsResponse
        {
            Heading = heading,
            Artists = artists1.Select(a => new NewArtistDto { Name = a.Name, FirstSeenUtc = a.FirstSeenUtc }).ToList(),
        });
    }

    [Function("Top")]
    public async Task<IActionResult> Top(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "top")] HttpRequest req,
        CancellationToken ct)
    {
        var year = TryInt(req.Query["year"]) ?? TimeWindow.CurrentYearUtc();
        var month = TryInt(req.Query["month"]);
        if (month is < 1 or > 12)
            return new BadRequestObjectResult("month must be 1-12.");
        var by = ((string?)req.Query["by"] ?? "plays").ToLowerInvariant();
        if (by != "plays" && by != "minutes")
            return new BadRequestObjectResult("by must be 'plays' or 'minutes'.");
        var limit = TryInt(req.Query["limit"]) ?? 10;

        var byMinutes = by == "minutes";
        var rankings = await plays.TopArtistsAsync(year, month, byMinutes, limit, ct);

        return new OkObjectResult(new TopResponse
        {
            Year = year,
            Month = month,
            By = by,
            MinutesApproxWarning = byMinutes && rankings.Any(r => r.ApiPlayCount > 0),
            Artists = rankings.Select(r => new RankingDto
            {
                Name = r.Name,
                PlayCount = r.PlayCount,
                Minutes = r.TotalMs / 60000,
                ApiPlayCount = r.ApiPlayCount,
            }).ToList(),
        });
    }

    private static int? TryInt(string? value) => int.TryParse(value, out var n) ? n : null;
}