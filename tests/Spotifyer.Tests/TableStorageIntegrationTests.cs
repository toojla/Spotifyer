using Azure.Data.Tables;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Ingest;
using Spotifyer.Storage;

namespace Spotifyer.Tests;

/// <summary>
/// Exercises the real Azure.Data.Tables stores against Azurite (UseDevelopmentStorage=true).
/// Skips if Azurite is not reachable, so CI without Docker stays green.
/// </summary>
public class TableStorageIntegrationTests
{
    private const string ConnectionString = "UseDevelopmentStorage=true";

    private static async Task<TableServiceClient?> ConnectAsync()
    {
        try
        {
            var svc = new TableServiceClient(ConnectionString);
            await foreach (var _ in svc.QueryAsync(maxPerPage: 1))
                break;
            return svc;
        }
        catch
        {
            return null;
        }
    }

    private static Play Gdpr(string artist, string track, string uri, string isoTs, long ms) => new()
    {
        PlayedAtUtc = Keys.TruncateToSecondUtc(DateTimeOffset.Parse(isoTs)),
        SpotifyArtistId = null,
        ArtistName = artist,
        TrackName = track,
        TrackUri = uri,
        MsPlayed = ms,
        Source = PlaySource.Gdpr,
    };

    private static Play Api(string artist, string id, string track, string uri, string isoTs, long ms) => new()
    {
        PlayedAtUtc = Keys.TruncateToSecondUtc(DateTimeOffset.Parse(isoTs)),
        SpotifyArtistId = id,
        ArtistName = artist,
        TrackName = track,
        TrackUri = uri,
        MsPlayed = ms,
        Source = PlaySource.Api,
    };

    [Fact]
    public async Task FullScenario_AgainstAzurite()
    {
        var svc = await ConnectAsync();
        if (svc is null)
        {
            Console.WriteLine("SKIP: Azurite not reachable (UseDevelopmentStorage=true).");
            return;
        }

        // Clean slate.
        foreach (var name in TableNames.All)
        {
            try { await svc.DeleteTableAsync(name); } catch { /* not present */ }
        }
        // DeleteTable is async server-side; recreate with a small retry to avoid 409 "being deleted".
        await RetryEnsureTablesAsync(svc);

        var artists = new TableArtistStore(svc);
        var plays = new TablePlayStore(svc);
        var stats = new TableStatsStore(svc);
        var ingestor = new PlayIngestor(artists, plays, stats);

        var batch = new[]
        {
            Gdpr("Daft Punk", "One More Time", "spotify:track:omt", "2024-02-10T08:00:00Z", 320000),
            Gdpr("Daft Punk", "Aerodynamic", "spotify:track:aero", "2024-02-10T08:05:30Z", 210000),
            Gdpr("Tame Impala", "Let It Happen", "spotify:track:lih", "2024-05-21T20:15:10Z", 467000),
            Gdpr("Tame Impala", "Let It Happen", "spotify:track:lih", "2024-05-21T20:15:10Z", 467000), // dup
            Gdpr("Boards of Canada", "Roygbiv", "spotify:track:roy", "2024-11-01T12:00:00Z", 150000),
            Gdpr("Therapy?", "Screamager", "spotify:track:scr", "2024-08-15T21:00:00Z", 180000), // '?' forbidden in Table keys -> escaped name key
            Gdpr("AC/DC", "Thunderstruck", "spotify:track:thun", "2024-09-02T17:30:00Z", 292000), // '/' likewise
            Gdpr("Tame Impala", "The Less I Know the Better", "spotify:track:tlik", "2025-01-15T09:30:00Z", 216000),
            Gdpr("Khruangbin", "Maria Tambien", "spotify:track:maria", "2025-03-03T18:45:00Z", 250000),
            Gdpr("Khruangbin", "August 10", "spotify:track:aug", "2025-03-03T18:49:30Z", 200000),
            Gdpr("Khruangbin", "White Gloves", "spotify:track:wg", "2025-03-04T10:00:00Z", 230000),
            Gdpr("Fred again..", "Delilah", "spotify:track:del", "2025-07-04T22:10:00Z", 230000),
        };

        var r1 = await ingestor.IngestBatchAsync(batch, default);
        Assert.Equal(11, r1.Inserted);
        Assert.Equal(1, r1.Deduped);

        // API play for an existing name-only artist -> reconciles (backfills Spotify id), distinct track.
        await ingestor.IngestBatchAsync(new[]
        {
            Api("Tame Impala", "5INjqkS1o8h1imAzPqGZBb", "Elephant", "spotify:track:ele", "2025-06-01T12:00:00Z", 200000),
        }, default);

        var st = await stats.GetAsync(default);
        Assert.Equal(12, st.PlayCount);
        Assert.Equal(7, st.ArtistCount);

        var na2024 = await artists.FirstSeenBetweenAsync("2024-01-01T00:00:00Z", "2025-01-01T00:00:00Z", null, default);
        Assert.Equal(5, na2024.Count);   // Daft Punk, Tame Impala, Therapy?, AC/DC, Boards of Canada

        var na2025 = await artists.FirstSeenBetweenAsync("2025-01-01T00:00:00Z", "2026-01-01T00:00:00Z", null, default);
        Assert.Equal(2, na2025.Count);   // Khruangbin, Fred again.. (Tame Impala first seen 2024)

        var top2024 = await plays.TopArtistsAsync(2024, month: null, byMinutes: false, 10, default);
        Assert.Equal("Daft Punk", top2024[0].Name);
        Assert.Equal(2, top2024[0].PlayCount);

        var top2025 = await plays.TopArtistsAsync(2025, month: null, byMinutes: false, 10, default);
        Assert.Equal("Khruangbin", top2025[0].Name);
        Assert.Equal(3, top2025[0].PlayCount);

        // Month filter: the PlayedAtUtc range is applied server-side within the year partition.
        var march2025 = Assert.Single(await plays.TopArtistsAsync(2025, month: 3, byMinutes: false, 10, default));
        Assert.Equal("Khruangbin", march2025.Name);
        Assert.Equal(3, march2025.PlayCount);
        Assert.Equal("Tame Impala", Assert.Single(await plays.TopArtistsAsync(2025, month: 1, byMinutes: false, 10, default)).Name);
        Assert.Empty(await plays.TopArtistsAsync(2025, month: 2, byMinutes: false, 10, default));

        var all = await artists.FirstSeenBetweenAsync("0001-01-01T00:00:00Z", null, null, default);
        var tame = Assert.Single(all, a => a.Name == "Tame Impala");
        Assert.Equal("5INjqkS1o8h1imAzPqGZBb", tame.SpotifyId);   // reconciled
        Assert.Equal("2024-05-21T20:15:10Z", tame.FirstSeenUtc);  // first-seen stays in 2024

        // Forbidden-key-char artists round-trip with escaped name keys.
        var therapy = Assert.Single(all, a => a.Name == "Therapy?");
        Assert.Equal("therapy%3f", therapy.NameKey);
        var acdc = Assert.Single(all, a => a.Name == "AC/DC");
        Assert.Equal("ac%2fdc", acdc.NameKey);

        // Analytics read paths: year scan round-trips full fidelity; artist point-read + full scan.
        var year2024 = await plays.GetYearAsync(2024, default);
        Assert.Equal(6, year2024.Count);
        Assert.All(year2024, p => Assert.StartsWith("2024", p.PlayedAtUtc));
        Assert.Contains(year2024, p => p.Source == PlaySource.Gdpr && p.TrackUri == "spotify:track:omt");

        var tamePoint = await artists.GetByNameKeyAsync("tame impala", default);
        Assert.Equal("5INjqkS1o8h1imAzPqGZBb", tamePoint?.SpotifyId);
        Assert.Null(await artists.GetByNameKeyAsync("nobody", default));
        Assert.Equal(7, (await artists.GetAllAsync(default)).Count);

        // Genre enrichment: pipe-encoded round-trip + pending-set semantics (name-based:
        // every artist qualifies; refresh re-includes checked-but-unmatched artists).
        Assert.Equal(7, (await artists.GetPendingGenreEnrichmentAsync(null, false, default)).Count);
        await artists.ApplyGenresAsync("tame impala", ["psychedelic rock", "neo-psychedelia"], "2026-01-01T00:00:00Z", default);
        await artists.ApplyGenresAsync("ac%2fdc", [], "2026-01-01T00:00:00Z", default);   // checked, no match
        var tameEnriched = await artists.GetByNameKeyAsync("tame impala", default);
        Assert.Equal(["psychedelic rock", "neo-psychedelia"], tameEnriched!.Genres);
        Assert.Equal(5, (await artists.GetPendingGenreEnrichmentAsync(null, false, default)).Count);
        Assert.Equal(6, (await artists.GetPendingGenreEnrichmentAsync(null, true, default)).Count);   // refresh re-includes AC/DC

        // Idempotency: re-ingesting the whole batch inserts nothing.
        var r2 = await ingestor.IngestBatchAsync(batch, default);
        Assert.Equal(0, r2.Inserted);
        Assert.Equal(12, r2.Deduped);
        Assert.Equal(12, (await stats.GetAsync(default)).PlayCount);
    }

    private static async Task RetryEnsureTablesAsync(TableServiceClient svc)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await StorageRegistration.EnsureTablesAsync(svc);
                return;
            }
            catch when (attempt < 10)
            {
                await Task.Delay(500);
            }
        }
    }
}