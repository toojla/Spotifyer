using Spotifyer.Core.Analytics;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Enrichment;

namespace Spotifyer.Tests;

public class EnrichmentTests
{
    /// <summary>Serves canned genres by name key; unmatched artists get an empty list.</summary>
    private sealed class FakeGenreSource : IGenreSource
    {
        public Dictionary<string, string[]> ByNameKey { get; } = new();
        public List<string> Asked { get; } = new();
        public int? ThrowAfter { get; set; }

        public Task<IReadOnlyList<string>> GetGenresAsync(Artist artist, CancellationToken ct)
        {
            if (ThrowAfter is int limit && Asked.Count >= limit)
                throw new HttpRequestException("503 storm");
            Asked.Add(artist.NameKey);
            IReadOnlyList<string> result = ByNameKey.TryGetValue(artist.NameKey, out var genres) ? genres : [];
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task Enrich_CoversAllArtists_IncludingGdprOnlyOnes()
    {
        var stores = new InMemoryStores();
        var source = new FakeGenreSource();
        await stores.Artists.UpsertAsync("id-api", "Api Artist", Keys.NameKey("Api Artist"), "2024-01-01T00:00:00Z", default);
        await stores.Artists.UpsertAsync(null, "Gdpr Only", Keys.NameKey("Gdpr Only"), "2015-01-01T00:00:00Z", default);
        source.ByNameKey[Keys.NameKey("Gdpr Only")] = ["dansband"];

        var summary = await new GenreEnrichmentService(source, stores.Artists).EnrichAsync(null, refresh: false, default);

        Assert.Equal(2, summary.Candidates);   // name-based: no Spotify id required
        Assert.Equal(2, summary.Updated);
        Assert.Equal(1, summary.WithGenres);
        Assert.Equal(1, summary.WithoutGenres);
        var gdpr = await stores.Artists.GetByNameKeyAsync(Keys.NameKey("Gdpr Only"), default);
        Assert.Equal(["dansband"], gdpr!.Genres);
    }

    [Fact]
    public async Task Enrich_UnmatchedArtistsLeaveThePendingSet_AndRefreshReChecksThem()
    {
        var stores = new InMemoryStores();
        var source = new FakeGenreSource();
        await stores.Artists.UpsertAsync(null, "Obscure Band", Keys.NameKey("Obscure Band"), "2015-01-01T00:00:00Z", default);

        var service = new GenreEnrichmentService(source, stores.Artists);
        var first = await service.EnrichAsync(null, refresh: false, default);
        Assert.Equal(1, first.Candidates);
        Assert.Equal(1, first.WithoutGenres);

        // Watermarked as no-match: a normal re-run skips it entirely.
        var second = await service.EnrichAsync(null, refresh: false, default);
        Assert.Equal(0, second.Candidates);
        Assert.Single(source.Asked);

        // The source has since learned the artist; --refresh re-checks and picks it up.
        source.ByNameKey[Keys.NameKey("Obscure Band")] = ["obscure metal"];
        var refreshed = await service.EnrichAsync(null, refresh: true, default);
        Assert.Equal(1, refreshed.Candidates);
        Assert.Equal(1, refreshed.WithGenres);
        var artist = await stores.Artists.GetByNameKeyAsync(Keys.NameKey("Obscure Band"), default);
        Assert.Equal(["obscure metal"], artist!.Genres);
    }

    [Fact]
    public async Task Enrich_RespectsMaxArtists()
    {
        var stores = new InMemoryStores();
        var source = new FakeGenreSource();
        for (var i = 0; i < 10; i++)
            await stores.Artists.UpsertAsync(null, $"Artist {i}", Keys.NameKey($"Artist {i}"), "2024-01-01T00:00:00Z", default);

        var summary = await new GenreEnrichmentService(source, stores.Artists).EnrichAsync(maxArtists: 4, refresh: false, default);

        Assert.Equal(4, summary.Candidates);
        Assert.Equal(4, source.Asked.Count);
    }

    [Fact]
    public async Task Enrich_KeepsPartialProgress_WhenTheSourceStartsFailing()
    {
        var stores = new InMemoryStores();
        var source = new FakeGenreSource { ThrowAfter = 2 };
        for (var i = 0; i < 5; i++)
        {
            await stores.Artists.UpsertAsync(null, $"Artist {i}", Keys.NameKey($"Artist {i}"), "2024-01-01T00:00:00Z", default);
            source.ByNameKey[Keys.NameKey($"Artist {i}")] = ["genre"];
        }

        var summary = await new GenreEnrichmentService(source, stores.Artists).EnrichAsync(null, refresh: false, default);

        Assert.Equal(5, summary.Candidates);
        Assert.Equal(2, summary.Updated);   // stopped early, no exception surfaced
        Assert.Equal(3, (await stores.Artists.GetPendingGenreEnrichmentAsync(null, false, default)).Count);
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
        var resp = await svc.TopGenresAsync(2024, month: null, byMinutes: false, 10, default);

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

    [Fact]
    public async Task TopGenres_MonthFilter_ScopesRankingAndCoverageToThatMonth()
    {
        var stores = new InMemoryStores();
        await stores.Ingestor().IngestBatchAsync(
        [
            new Play { PlayedAtUtc = "2024-05-01T10:00:00Z", SpotifyArtistId = null, ArtistName = "A", TrackName = "T1", TrackUri = "spotify:track:1", MsPlayed = 120000, Source = PlaySource.Gdpr },
            new Play { PlayedAtUtc = "2024-05-02T10:00:00Z", SpotifyArtistId = null, ArtistName = "NoGenres", TrackName = "T2", TrackUri = "spotify:track:2", MsPlayed = 60000, Source = PlaySource.Gdpr },
            new Play { PlayedAtUtc = "2024-06-01T10:00:00Z", SpotifyArtistId = null, ArtistName = "B", TrackName = "T3", TrackUri = "spotify:track:3", MsPlayed = 60000, Source = PlaySource.Gdpr },
        ], default);
        await stores.Artists.ApplyGenresAsync(Keys.NameKey("A"), ["jazz"], "2026-01-01T00:00:00Z", default);
        await stores.Artists.ApplyGenresAsync(Keys.NameKey("B"), ["metal"], "2026-01-01T00:00:00Z", default);

        var svc = new AnalyticsService(stores.Plays, stores.Artists, stores.Stats);
        var may = await svc.TopGenresAsync(2024, month: 5, byMinutes: false, 10, default);

        Assert.Equal(5, may.Month);
        Assert.Equal("jazz", Assert.Single(may.Genres).Genre);   // June's metal play is out of scope
        Assert.Equal(2, may.TotalPlays);                         // coverage is over May's plays only
        Assert.Equal(1, may.CoveredPlays);
        Assert.Equal(50.0, may.CoveragePercent);
    }
}