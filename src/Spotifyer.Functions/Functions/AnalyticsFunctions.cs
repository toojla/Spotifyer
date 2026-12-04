using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Spotifyer.Core.Analytics;
using Spotifyer.Core.Domain;

namespace Spotifyer.Functions.Functions;

/// <summary>
/// Read-only analytics endpoints. Thin: parse query params, call AnalyticsService, return JSON.
/// (status/new-artists/top stay in QueryFunctions.)
/// </summary>
public sealed class AnalyticsFunctions(AnalyticsService analytics)
{
    [Function("TopTracks")]
    public async Task<IActionResult> TopTracks(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "top-tracks")] HttpRequest req,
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

        return new OkObjectResult(await analytics.TopTracksAsync(year, month, by == "minutes", limit, ct));
    }

    [Function("Wrapped")]
    public async Task<IActionResult> Wrapped(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "wrapped")] HttpRequest req,
        CancellationToken ct)
    {
        var year = TryInt(req.Query["year"]) ?? TimeWindow.CurrentYearUtc();
        return new OkObjectResult(await analytics.WrappedAsync(year, ct));
    }

    [Function("ArtistDetail")]
    public async Task<IActionResult> ArtistDetail(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "artist")] HttpRequest req,
        CancellationToken ct)
    {
        // Query param rather than route segment so names like "AC/DC" don't fight route matching.
        var name = (string?)req.Query["name"];
        if (string.IsNullOrWhiteSpace(name))
            return new BadRequestObjectResult("name is required.");

        var detail = await analytics.ArtistDetailAsync(name, ct);
        return detail is null
            ? new NotFoundObjectResult($"No artist matching '{name}'.")
            : new OkObjectResult(detail);
    }

    [Function("Compare")]
    public async Task<IActionResult> Compare(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "compare")] HttpRequest req,
        CancellationToken ct)
    {
        var yearA = TryInt(req.Query["yearA"]);
        var yearB = TryInt(req.Query["yearB"]);
        if (yearA is null || yearB is null)
            return new BadRequestObjectResult("yearA and yearB are required.");
        var limit = TryInt(req.Query["limit"]) ?? 15;

        return new OkObjectResult(await analytics.CompareAsync(yearA.Value, yearB.Value, limit, ct));
    }

    [Function("Forgotten")]
    public async Task<IActionResult> Forgotten(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "forgotten")] HttpRequest req,
        CancellationToken ct)
    {
        var minPlays = TryInt(req.Query["minPlays"]) ?? 25;
        var limit = TryInt(req.Query["limit"]) ?? 20;
        return new OkObjectResult(await analytics.ForgottenAsync(minPlays, limit, DateTimeOffset.UtcNow, ct));
    }

    [Function("Clock")]
    public async Task<IActionResult> Clock(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "clock")] HttpRequest req,
        CancellationToken ct)
    {
        var year = TryInt(req.Query["year"]) ?? TimeWindow.CurrentYearUtc();
        return new OkObjectResult(await analytics.ClockAsync(year, ct));
    }

    [Function("TopGenres")]
    public async Task<IActionResult> TopGenres(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "top-genres")] HttpRequest req,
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

        return new OkObjectResult(await analytics.TopGenresAsync(year, month, by == "minutes", limit, ct));
    }

    [Function("History")]
    public async Task<IActionResult> History(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "history")] HttpRequest req,
        CancellationToken ct)
    {
        var limit = Math.Clamp(TryInt(req.Query["limit"]) ?? 20, 1, 500);
        return new OkObjectResult(await analytics.HistoryAsync(limit, ct));
    }

    [Function("Milestones")]
    public async Task<IActionResult> Milestones(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "milestones")] HttpRequest req,
        CancellationToken ct)
    {
        return new OkObjectResult(await analytics.MilestonesAsync(DateTimeOffset.UtcNow, ct));
    }

    [Function("Export")]
    public async Task<IActionResult> Export(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "export")] HttpRequest req,
        CancellationToken ct)
    {
        var year = TryInt(req.Query["year"]);
        if (year is null)
            return new BadRequestObjectResult("year is required (the CLI pages exports per year).");
        return new OkObjectResult(await analytics.ExportYearAsync(year.Value, ct));
    }

    private static int? TryInt(string? value) => int.TryParse(value, out var n) ? n : null;
}