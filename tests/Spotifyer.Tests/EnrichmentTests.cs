using Spotifyer.Core.Analytics;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Enrichment;
using Spotifyer.Core.Spotify;

namespace Spotifyer.Tests;

public class EnrichmentTests
{
    /// <summary>Serves canned genres; unknown ids are simply absent from the result (like Spotify).</summary>
    private sealed class FakeGateway : ISpotifyGateway
    {
        public Dictionary<string, string[]> GenresById { get; } = new();
        public List<int> BatchSizes { get; } = new();

        public Task<RecentlyPlayedPage> GetRecentlyPlayedAsync(long? afterUnixMs, CancellationToken ct) =>
            throw new NotSupportedException("Enrichment tests never sync.");

        public Task<IReadOnlyList<ArtistGenreInfo>> GetArtistsGenresAsync(IReadOnlyList<string> spotifyIds, CancellationToken ct)
        {
            BatchSizes.Add(spotifyIds.Count);
            IReadOnlyList<ArtistGenreInfo> result = spotifyIds
                .Where(GenresById.ContainsKey)
                .Select(id => new ArtistGenreInfo(id, GenresById[id]))
                .ToList();
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task Enrich_ChunksAtFifty_AndSkipsArtistsWithoutSpotifyId()
    {
        var stores = new InMemoryStores();
        var gateway = new FakeGateway();
        for (var i = 0; i < 60; i++)
        {
            await stores.Artists.UpsertAsync($"id-{i}", $"Artist {i}", Keys.NameKey($"Artist {i}"), "2024-01-01T00:00:00Z", default);
            gateway.GenresById[$"id-{i}"] = ["indie rock"];
        }
        await stores.Artists.UpsertAsync(null, "Gdpr Only", Keys.NameKey("Gdpr Only"), "2024-01-01T00:00:00Z", default);

        var summary = await new GenreEnrichmentService(gateway, stores.Artists).EnrichAsync(null, default);

        Assert.Equal([50, 10], gateway.BatchSizes);   // chunked at Spotify's limit
        Assert.Equal(60, summary.Candidates);          // GDPR-only artist never a candidate
        Assert.Equal(60, summary.Updated);
        Assert.Equal(60, summary.WithGenres);
        Assert.Equal(0, summary.WithoutGenres);
    }

    [Fact]
    public async Task Enrich_ZeroGenreAndDeletedArtists_LeaveThePendingSet()
    {
        var stores = new InMemoryStores();
        var gateway = new FakeGateway();
        await stores.Artists.UpsertAsync("id-known", "Known", Keys.NameKey("Known"), "2024-01-01T00:00:00Z", default);
        await stores.Artists.UpsertAsync("id-empty", "No Genres", Keys.NameKey("No Genres"), "2024-01-01T00:00:00Z", default);
        await stores.Artists.UpsertAsync("id-gone", "Deleted On Spotify", Keys.NameKey("Deleted On Spotify"), "2024-01-01T00:00:00Z", default);
        gateway.GenresById["id-known"] = ["shoegaze", "dream pop"];
        gateway.GenresById["id-empty"] = [];
        // id-gone deliberately absent from the response

        var service = new GenreEnrichmentService(gateway, stores.Artists);
        var first = await service.EnrichAsync(null, default);
        Assert.Equal(3, first.Candidates);
        Assert.Equal(1, first.WithGenres);
        Assert.Equal(2, first.WithoutGenres);

        var known = await stores.Artists.GetByNameKeyAsync(Keys.NameKey("Known"), default);
        Assert.Equal(["shoegaze", "dream pop"], known!.Genres);

        // Idempotent: everyone got a watermark, so a re-run finds nothing to do.
        var second = await service.EnrichAsync(null, default);
        Assert.Equal(0, second.Candidates);
        Assert.Equal(0, second.Updated);
        Assert.Empty(gateway.BatchSizes.Skip(1));   // no second API call was made
    }

    [Fact]
    public async Task Enrich_RespectsMaxArtists()
    {
        var stores = new InMemoryStores();
        var gateway = new FakeGateway();
        for (var i = 0; i < 10; i++)
            await stores.Artists.UpsertAsync($"id-{i}", $"Artist {i}", Keys.NameKey($"Artist {i}"), "2024-01-01T00:00:00Z", default);

        var summary = await new GenreEnrichmentService(gateway, stores.Artists).EnrichAsync(maxArtists: 4, default);

        Assert.Equal(4, summary.Candidates);
        Assert.Equal(4, summary.Updated);
        Assert.Equal([4], gateway.BatchSizes);
    }

    [Fact]
    public async Task TopGenres_FullCreditPerGenre_AndHonestCoverage()
    {
        var stores = new InMemoryStores();
        await stores.Ingestor().IngestBatchAsync(
        [
            new Play { PlayedAtUtc = "2024-01-01T10:00:00Z", SpotifyArtistId = "id-a", ArtistName = "A", TrackName = "T1", TrackUri = "spotify:track:1", MsPlayed = 120000, Source = PlaySource.Api },
            new Play { PlayedAtUtc = "2024-01-02T10:00:00Z", SpotifyArtistId = "id-a", ArtistName = "A", TrackName = "T2", TrackUri = "spotify:track:2", MsPlayed = 120000, Source = PlaySource.Api },
            new Play { PlayedAtUtc = "2024-01-03T10:00:00Z", SpotifyArtistId = "id-b", ArtistName = "B", TrackName = "T3", TrackUri = "spotify:track:3", MsPlayed = 60000, Source = PlaySource.Api },
            new Play { PlayedAtUtc = "2024-01-04T10:00:00Z", SpotifyArtistId = null, ArtistName = "NoGenres", TrackName = "T4", TrackUri = "spotify:track:4", MsPlayed = 60000, Source = PlaySource.Gdpr },
        ], default);
        await stores.Artists.ApplyGenresAsync(Keys.NameKey("A"), ["electronic", "house"], "2026-01-01T00:00:00Z", default);
        await stores.Artists.ApplyGenresAsync(Keys.NameKey("B"), ["electronic"], "2026-01-01T00:00:00Z", default);

        var svc = new AnalyticsService(stores.Plays, stores.Artists, stores.Stats);
        var resp = await svc.TopGenresAsync(2024, byMinutes: false, 10, default);

        Assert.Equal(4, resp.TotalPlays);
        Assert.Equal(3, resp.CoveredPlays);            // NoGenres' play is uncovered
        Assert.Equal(75.0, resp.CoveragePercent);

        var electronic = resp.Genres.Single(g => g.Genre == "electronic");
        Assert.Equal(3, electronic.PlayCount);         // A(2) + B(1)
        Assert.Equal(2, electronic.ArtistCount);
        var house = resp.Genres.Single(g => g.Genre == "house");
        Assert.Equal(2, house.PlayCount);              // full credit: A's plays count here too
        Assert.Equal("electronic", resp.Genres[0].Genre);
    }
}
