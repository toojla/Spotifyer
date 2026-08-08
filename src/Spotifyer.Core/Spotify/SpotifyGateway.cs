using System.Net;
using Microsoft.Extensions.Logging;
using SpotifyAPI.Web;
using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Spotify;

/// <summary>Live implementation backed by SpotifyAPI-NET, with simple 429 retry/backoff.</summary>
public sealed class SpotifyGateway(SpotifyClient client, ILogger? logger = null) : ISpotifyGateway
{
    private const int PageLimit = 50;
    private const int MaxRetries = 4;

    public async Task<RecentlyPlayedPage> GetRecentlyPlayedAsync(long? afterUnixMs, CancellationToken ct)
    {
        var request = new PlayerRecentlyPlayedRequest { Limit = PageLimit };
        if (afterUnixMs is long after)
            request.After = after;

        var paging = await WithRetry(() => client.Player.GetRecentlyPlayed(request), ct);
        var items = paging.Items ?? new List<PlayHistoryItem>();

        var plays = new List<Play>(items.Count);
        long? maxMs = null;

        foreach (var item in items)
        {
            if (item.Track is null)
                continue;

            var playedAt = new DateTimeOffset(DateTime.SpecifyKind(item.PlayedAt, DateTimeKind.Utc));
            var ms = playedAt.ToUnixTimeMilliseconds();
            if (maxMs is null || ms > maxMs)
                maxMs = ms;

            var primaryArtist = item.Track.Artists?.FirstOrDefault();
            plays.Add(new Play
            {
                PlayedAtUtc = Keys.TruncateToSecondUtc(playedAt),
                SpotifyArtistId = primaryArtist?.Id,
                ArtistName = primaryArtist?.Name ?? "Unknown Artist",
                TrackName = item.Track.Name,
                TrackUri = item.Track.Uri,
                AlbumName = item.Track.Album?.Name,
                MsPlayed = item.Track.DurationMs,   // duration proxy; API does not report listened ms
                Source = PlaySource.Api,
            });
        }

        return new RecentlyPlayedPage(plays, maxMs);
    }

    // Spotify removed the batch GET /artists endpoint (SpotifyAPI-NET marks GetSeveral
    // obsolete), so this fetches one artist per call; WithRetry still absorbs 429s. Callers
    // keep enrichment runs bounded so a request never outlives Azure's HTTP response window.
    public async Task<IReadOnlyList<ArtistGenreInfo>> GetArtistsGenresAsync(IReadOnlyList<string> spotifyIds, CancellationToken ct)
    {
        if (spotifyIds.Count > 50)
            throw new ArgumentException("Pass at most 50 ids per call (callers chunk).", nameof(spotifyIds));

        var results = new List<ArtistGenreInfo>(spotifyIds.Count);
        foreach (var id in spotifyIds)
        {
            ct.ThrowIfCancellationRequested();
            FullArtist artist;
            try
            {
                artist = await WithRetry(() => client.Artists.Get(id, ct), ct);
            }
            catch (APIException ex) when (ex.Response?.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
            {
                continue;   // deleted/unknown id -> absent from the result; the caller records it zero-genre
            }
            results.Add(new ArtistGenreInfo(artist.Id, artist.Genres ?? new List<string>()));
        }
        return results;
    }

    private async Task<T> WithRetry<T>(Func<Task<T>> action, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (APITooManyRequestsException ex) when (attempt < MaxRetries)
            {
                var wait = ex.RetryAfter > TimeSpan.Zero ? ex.RetryAfter : TimeSpan.FromSeconds(1 << attempt);
                logger?.LogWarning("Spotify rate limited; waiting {Seconds}s before retry...", wait.TotalSeconds);
                await Task.Delay(wait, ct);
            }
        }
    }
}