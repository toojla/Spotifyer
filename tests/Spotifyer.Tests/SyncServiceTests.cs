using Spotifyer.Core.Domain;
using Spotifyer.Core.Spotify;

namespace Spotifyer.Tests;

public class SyncServiceTests
{
    /// <summary>Returns its canned page when asked for "everything" (after == null), else empty.</summary>
    private sealed class FakeGateway : ISpotifyGateway
    {
        private readonly RecentlyPlayedPage _page;
        public int Calls { get; private set; }

        public FakeGateway(RecentlyPlayedPage page) => _page = page;

        public Task<RecentlyPlayedPage> GetRecentlyPlayedAsync(long? afterUnixMs, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(afterUnixMs is null
                ? _page
                : new RecentlyPlayedPage(Array.Empty<Play>(), null));
        }

        public Task<IReadOnlyList<ArtistGenreInfo>> GetArtistsGenresAsync(IReadOnlyList<string> spotifyIds, CancellationToken ct) =>
            throw new NotSupportedException("Sync tests never enrich.");
    }

    private static RecentlyPlayedPage TwoPlayPage()
    {
        var t1 = DateTimeOffset.Parse("2026-06-01T10:00:00Z");
        var t2 = DateTimeOffset.Parse("2026-06-01T11:00:00Z");
        var plays = new[]
        {
            new Play { PlayedAtUtc = Keys.TruncateToSecondUtc(t1), SpotifyArtistId = "a1", ArtistName = "Alpha", TrackUri = "spotify:track:a", TrackName = "TA", MsPlayed = 200000, Source = PlaySource.Api },
            new Play { PlayedAtUtc = Keys.TruncateToSecondUtc(t2), SpotifyArtistId = "b1", ArtistName = "Beta", TrackUri = "spotify:track:b", TrackName = "TB", MsPlayed = 180000, Source = PlaySource.Api },
        };
        return new RecentlyPlayedPage(plays, t2.ToUnixTimeMilliseconds());
    }

    private static SyncService NewSync(InMemoryStores s, ISpotifyGateway gateway) =>
        new(gateway, s.Ingestor(), s.SyncState);

    [Fact]
    public async Task FirstSync_IngestsAndPersistsCursor()
    {
        var s = new InMemoryStores();
        var gateway = new FakeGateway(TwoPlayPage());

        var summary = await NewSync(s, gateway).SyncAsync(maxPages: null, CancellationToken.None);

        Assert.Equal(2, summary.Inserted);
        Assert.NotNull(summary.CursorMs);
        Assert.Equal(2, (await s.Stats.GetAsync(default)).PlayCount);

        var state = await s.SyncState.GetAsync(default);
        Assert.NotNull(state);
        Assert.Equal(summary.CursorMs, state!.LastAfterMs);
        Assert.NotNull(state.LastRunUtc);
        Assert.Null(state.PrevRunUtc); // first run has no predecessor
    }

    [Fact]
    public async Task SecondSync_WithCursor_IsNoOp_AndRotatesRunTimestamps()
    {
        var s = new InMemoryStores();
        var gateway = new FakeGateway(TwoPlayPage());
        var sync = NewSync(s, gateway);

        await sync.SyncAsync(maxPages: null, CancellationToken.None);
        var firstRunUtc = (await s.SyncState.GetAsync(default))!.LastRunUtc;

        var second = await sync.SyncAsync(maxPages: null, CancellationToken.None);

        Assert.Equal(0, second.Inserted);
        Assert.Equal(2, (await s.Stats.GetAsync(default)).PlayCount);

        var state = await s.SyncState.GetAsync(default);
        Assert.Equal(firstRunUtc, state!.PrevRunUtc);
    }
}
