using Spotifyer.Core.Domain;

namespace Spotifyer.Tests;

public class IngestionTests
{
    private static Play GdprPlay(string artist, string track, string uri, DateTimeOffset at, long ms) => new()
    {
        PlayedAtUtc = Keys.TruncateToSecondUtc(at),
        SpotifyArtistId = null,
        ArtistName = artist,
        TrackName = track,
        TrackUri = uri,
        MsPlayed = ms,
        Source = PlaySource.Gdpr,
    };

    private static Play ApiPlay(string artist, string artistId, string track, string uri, DateTimeOffset at, long ms) => new()
    {
        PlayedAtUtc = Keys.TruncateToSecondUtc(at),
        SpotifyArtistId = artistId,
        ArtistName = artist,
        TrackName = track,
        TrackUri = uri,
        MsPlayed = ms,
        Source = PlaySource.Api,
    };

    [Fact]
    public async Task RepeatedIngest_IsIdempotent()
    {
        var s = new InMemoryStores();
        var ingestor = s.Ingestor();
        var play = GdprPlay("Daft Punk", "One More Time", "spotify:track:x", DateTimeOffset.Parse("2024-02-10T08:00:00Z"), 320000);

        var first = await ingestor.IngestBatchAsync(new[] { play }, default);
        var second = await ingestor.IngestBatchAsync(new[] { play }, default);

        Assert.Equal(1, first.Inserted);
        Assert.Equal(1, second.Deduped);
        Assert.Equal(0, second.Inserted);

        var stats = await s.Stats.GetAsync(default);
        Assert.Equal(1, stats.PlayCount);
        Assert.Equal(1, stats.ArtistCount);
    }

    [Fact]
    public async Task ApiPlay_BackfillsSpotifyId_OnExistingGdprArtist()
    {
        var s = new InMemoryStores();
        var ingestor = s.Ingestor();

        await ingestor.IngestBatchAsync(new[]
        {
            GdprPlay("Tame Impala", "Let It Happen", "spotify:track:lih", DateTimeOffset.Parse("2024-05-21T20:15:10Z"), 467000),
        }, default);

        await ingestor.IngestBatchAsync(new[]
        {
            ApiPlay("Tame Impala", "5INjqkS1o8h1imAzPqGZBb", "The Less I Know the Better", "spotify:track:tlik",
                    DateTimeOffset.Parse("2025-01-15T09:30:00Z"), 216000),
        }, default);

        Assert.Equal(1, await s.Artists.CountAsync(default));
        Assert.Equal(2, (await s.Stats.GetAsync(default)).PlayCount);

        var artist = Assert.Single(await s.Artists.FirstSeenBetweenAsync("0001-01-01T00:00:00Z", null, null, default));
        Assert.Equal("5INjqkS1o8h1imAzPqGZBb", artist.SpotifyId);
        Assert.Equal("2024-05-21T20:15:10Z", artist.FirstSeenUtc); // first-seen pulled back to the GDPR date
    }

    [Fact]
    public async Task SameListen_FromBothSources_Dedups()
    {
        var s = new InMemoryStores();
        var ingestor = s.Ingestor();
        var when = DateTimeOffset.Parse("2024-02-10T08:00:00Z");

        await ingestor.IngestBatchAsync(new[]
        {
            GdprPlay("Daft Punk", "One More Time", "spotify:track:omt", when, 320000),
        }, default);

        var result = await ingestor.IngestBatchAsync(new[]
        {
            ApiPlay("Daft Punk", "4tZwfgrHOc3mvqYlEYSvVi", "One More Time", "spotify:track:omt", when, 320000),
        }, default);

        Assert.Equal(0, result.Inserted);
        Assert.Equal(1, result.Deduped);
        Assert.Equal(1, (await s.Stats.GetAsync(default)).PlayCount);
        Assert.Equal(1, await s.Artists.CountAsync(default));

        var artist = Assert.Single(await s.Artists.FirstSeenBetweenAsync("0001-01-01T00:00:00Z", null, null, default));
        Assert.Equal("4tZwfgrHOc3mvqYlEYSvVi", artist.SpotifyId);
    }
}
