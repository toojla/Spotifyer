using Spotifyer.Core.Analytics;
using Spotifyer.Core.Domain;

namespace Spotifyer.Tests;

/// <summary>
/// AnalyticsService against the in-memory stores, seeded through PlayIngestor so the
/// real key recipes (dedup + artist name keys) are exercised.
/// </summary>
public class AnalyticsTests
{
    private static Play Gdpr(string artist, string? track, string? uri, string isoTs, long ms) => new()
    {
        PlayedAtUtc = Keys.TruncateToSecondUtc(DateTimeOffset.Parse(isoTs)),
        SpotifyArtistId = null,
        ArtistName = artist,
        TrackName = track,
        TrackUri = uri,
        MsPlayed = ms,
        Source = PlaySource.Gdpr,
    };

    private static Play Api(string artist, string track, string uri, string isoTs, long ms) => new()
    {
        PlayedAtUtc = Keys.TruncateToSecondUtc(DateTimeOffset.Parse(isoTs)),
        SpotifyArtistId = "id-" + artist,
        ArtistName = artist,
        TrackName = track,
        TrackUri = uri,
        MsPlayed = ms,
        Source = PlaySource.Api,
    };

    private static async Task<AnalyticsService> SetupAsync(params Play[] plays)
    {
        var s = new InMemoryStores();
        await s.Ingestor().IngestBatchAsync(plays, default);
        return new AnalyticsService(s.Plays, s.Artists, s.Stats);
    }

    [Fact]
    public async Task TopTracks_GroupsByUri_AndByNameArtistWhenUriMissing()
    {
        var svc = await SetupAsync(
            Api("Daft Punk", "One More Time", "spotify:track:omt", "2024-01-01T10:00:00Z", 320000),
            Gdpr("Daft Punk", "One More Time", "spotify:track:omt", "2024-02-01T10:00:00Z", 320000),
            Gdpr("Daft Punk", "Aerodynamic", null, "2024-03-01T10:00:00Z", 210000),
            Gdpr("Daft Punk", "Aerodynamic", null, "2024-03-02T10:00:00Z", 210000),
            Gdpr("Tame Impala", "Aerodynamic", null, "2024-03-03T10:00:00Z", 210000)); // same title, other artist

        var resp = await svc.TopTracksAsync(2024, month: null, byMinutes: false, 10, default);

        Assert.Equal(3, resp.Tracks.Count);
        var omt = resp.Tracks.Single(t => t.Track == "One More Time");
        Assert.Equal(2, omt.PlayCount);
        Assert.Equal(1, omt.ApiPlayCount);
        var aeroDaft = resp.Tracks.Single(t => t.Track == "Aerodynamic" && t.Artist == "Daft Punk");
        Assert.Equal(2, aeroDaft.PlayCount);
        Assert.Single(resp.Tracks, t => t.Track == "Aerodynamic" && t.Artist == "Tame Impala");
    }

    [Fact]
    public async Task TopTracks_OrdersByMinutes_WhenRequested()
    {
        var svc = await SetupAsync(
            Gdpr("A", "Short But Frequent", "spotify:track:s", "2024-01-01T10:00:00Z", 60000),
            Gdpr("A", "Short But Frequent", "spotify:track:s", "2024-01-02T10:00:00Z", 60000),
            Gdpr("B", "One Long Epic", "spotify:track:l", "2024-01-03T10:00:00Z", 1200000));

        var byPlays = await svc.TopTracksAsync(2024, month: null, byMinutes: false, 10, default);
        var byMinutes = await svc.TopTracksAsync(2024, month: null, byMinutes: true, 10, default);

        Assert.Equal("Short But Frequent", byPlays.Tracks[0].Track);
        Assert.Equal("One Long Epic", byMinutes.Tracks[0].Track);
        Assert.False(byPlays.MinutesApproxWarning);   // all GDPR
    }

    [Fact]
    public async Task TopTracks_MonthFilter_KeepsOnlyThatUtcMonth()
    {
        var svc = await SetupAsync(
            Gdpr("A", "Feb Track", "spotify:track:feb", "2024-02-29T23:59:59Z", 100000),        // last second of Feb
            Gdpr("B", "Mar Track", "spotify:track:mar", "2024-03-01T00:00:00Z", 100000),        // first second of Mar
            Gdpr("B", "Mar Track", "spotify:track:mar", "2024-03-31T23:59:59Z", 100000),        // last second of Mar
            Gdpr("C", "Apr Track", "spotify:track:apr", "2024-04-01T00:00:00Z", 100000),        // first second of Apr
            Gdpr("D", "Other Year", "spotify:track:mar23", "2023-03-15T10:00:00Z", 100000));    // March, wrong year

        var march = await svc.TopTracksAsync(2024, month: 3, byMinutes: false, 10, default);
        var whole = await svc.TopTracksAsync(2024, month: null, byMinutes: false, 10, default);

        var only = Assert.Single(march.Tracks);
        Assert.Equal("Mar Track", only.Track);
        Assert.Equal(2, only.PlayCount);
        Assert.Equal(3, march.Month);
        Assert.Equal(3, whole.Tracks.Count);
        Assert.Null(whole.Month);
    }

    [Fact]
    public async Task Wrapped_ComputesTotals_Months_NewArtists_AndGdprOnlySkipRate()
    {
        var svc = await SetupAsync(
            Gdpr("Daft Punk", "One More Time", "spotify:track:omt", "2024-01-05T10:00:00Z", 320000),
            Gdpr("Daft Punk", "Aerodynamic", "spotify:track:aero", "2024-01-20T10:00:00Z", 10000),   // skip (<30s)
            Gdpr("Tame Impala", "Let It Happen", "spotify:track:lih", "2024-03-10T10:00:00Z", 467000),
            Api("Khruangbin", "Maria Tambien", "spotify:track:maria", "2024-06-01T10:00:00Z", 15000), // short but API -> not a skip
            Gdpr("Daft Punk", "Da Funk", "spotify:track:funk", "2023-05-01T10:00:00Z", 300000));      // other year

        var resp = await svc.WrappedAsync(2024, default);

        Assert.Equal(4, resp.TotalPlays);
        Assert.Equal(2, resp.PlaysByMonth[0]);   // Jan
        Assert.Equal(1, resp.PlaysByMonth[2]);   // Mar
        Assert.Equal(1, resp.PlaysByMonth[5]);   // Jun
        Assert.Equal(3, resp.DistinctArtists);
        Assert.Equal(4, resp.DistinctTracks);
        Assert.Equal(2, resp.NewArtistCount);    // Tame Impala + Khruangbin (Daft Punk first seen 2023)
        Assert.Equal("Daft Punk", resp.TopArtist?.Name);
        Assert.Equal(3, resp.SkipEligiblePlays); // GDPR plays only
        Assert.Equal(Math.Round(100.0 / 3, 1), resp.SkipRatePercent);
        Assert.True(resp.MinutesApproxWarning);  // an API play is present
    }

    [Fact]
    public async Task Wrapped_SkipRateIsNull_ForApiOnlyYear()
    {
        var svc = await SetupAsync(Api("A", "T", "spotify:track:t", "2025-01-01T10:00:00Z", 200000));
        var resp = await svc.WrappedAsync(2025, default);
        Assert.Null(resp.SkipRatePercent);
        Assert.Equal(0, resp.SkipEligiblePlays);
    }

    [Fact]
    public async Task ArtistDetail_RollsUpAcrossYears_AndSplitsSources()
    {
        var svc = await SetupAsync(
            Gdpr("Daft Punk", "Da Funk", "spotify:track:funk", "2015-05-01T10:00:00Z", 300000),
            Gdpr("Daft Punk", "Da Funk", "spotify:track:funk", "2015-06-01T10:00:00Z", 300000),
            Api("Daft Punk", "One More Time", "spotify:track:omt", "2024-01-01T10:00:00Z", 320000),
            Gdpr("Tame Impala", "Let It Happen", "spotify:track:lih", "2020-01-01T10:00:00Z", 467000));

        var resp = await svc.ArtistDetailAsync("  daft   PUNK ", default);   // normalization matches

        Assert.NotNull(resp);
        Assert.Equal("Daft Punk", resp!.Name);
        Assert.Equal(3, resp.TotalPlays);
        Assert.Equal(2, resp.Years.Count);
        Assert.Equal(2015, resp.Years[0].Year);
        Assert.Equal(2, resp.Years[0].GdprPlayCount);
        Assert.Equal(1, resp.Years.Single(y => y.Year == 2024).ApiPlayCount);
        Assert.Equal("2015-05-01T10:00:00Z", resp.FirstSeenUtc);
        Assert.Equal("Da Funk", resp.TopTracks[0].Track);
    }

    [Fact]
    public async Task ArtistDetail_ReturnsNull_ForUnknownArtist()
    {
        var svc = await SetupAsync(Gdpr("A", "T", "spotify:track:t", "2024-01-01T10:00:00Z", 100000));
        Assert.Null(await svc.ArtistDetailAsync("Nobody", default));
    }

    [Fact]
    public async Task Compare_SplitsSharedNewAndDropped()
    {
        var svc = await SetupAsync(
            Gdpr("OnlyIn2024", "T1", "spotify:track:1", "2024-02-01T10:00:00Z", 100000),
            Gdpr("Both", "T2", "spotify:track:2", "2024-03-01T10:00:00Z", 100000),
            Gdpr("Both", "T2", "spotify:track:2", "2025-03-01T10:00:00Z", 100000),
            Gdpr("OnlyIn2025", "T3", "spotify:track:3", "2025-04-01T10:00:00Z", 100000));

        var resp = await svc.CompareAsync(2024, 2025, 10, default);

        Assert.Equal(2, resp.A.Plays);
        Assert.Equal(2, resp.B.Plays);
        Assert.Equal(1, resp.SharedArtistCount);
        Assert.Equal("OnlyIn2025", Assert.Single(resp.NewInB).Name);
        Assert.Equal("OnlyIn2024", Assert.Single(resp.DroppedFromA).Name);
        Assert.Equal("Both", Assert.Single(resp.Shared).Name);
    }

    [Fact]
    public async Task Forgotten_AppliesThresholdAndTwelveMonthCutoff()
    {
        var svc = await SetupAsync(
            Gdpr("OldFave", "T", "spotify:track:a1", "2015-01-01T10:00:00Z", 100000),
            Gdpr("OldFave", "T", "spotify:track:a2", "2015-02-01T10:00:00Z", 100000),
            Gdpr("OldFave", "T", "spotify:track:a3", "2015-03-01T10:00:00Z", 100000),
            Gdpr("StillPlaying", "T", "spotify:track:b1", "2015-01-01T11:00:00Z", 100000),
            Gdpr("StillPlaying", "T", "spotify:track:b2", "2015-02-01T11:00:00Z", 100000),
            Gdpr("StillPlaying", "T", "spotify:track:b3", "2015-03-01T11:00:00Z", 100000),
            Gdpr("StillPlaying", "T", "spotify:track:b4", "2026-07-01T11:00:00Z", 100000),
            Gdpr("Casual", "T", "spotify:track:c1", "2015-04-01T10:00:00Z", 100000));

        var now = DateTimeOffset.Parse("2026-08-07T00:00:00Z");
        var resp = await svc.ForgottenAsync(minPlays: 3, limit: 10, now, default);

        var only = Assert.Single(resp.Artists);   // StillPlaying played recently, Casual below threshold
        Assert.Equal("OldFave", only.Name);
        Assert.Equal(2015, only.PeakYear);
        Assert.Equal(3, only.PeakYearPlays);

        var strict = await svc.ForgottenAsync(minPlays: 4, limit: 10, now, default);
        Assert.Empty(strict.Artists);
    }

    [Fact]
    public async Task Clock_BinsUtcHours_AndMondayFirstWeekdays()
    {
        // 2025-06-02 is a Monday; 2025-06-08 is a Sunday.
        var svc = await SetupAsync(
            Gdpr("A", "T", "spotify:track:1", "2025-06-02T14:10:00Z", 100000),
            Gdpr("A", "T", "spotify:track:2", "2025-06-02T14:50:00Z", 100000),
            Gdpr("A", "T", "spotify:track:3", "2025-06-08T23:05:00Z", 100000));

        var resp = await svc.ClockAsync(2025, default);

        Assert.Equal(2, resp.ByHour[14]);
        Assert.Equal(1, resp.ByHour[23]);
        Assert.Equal(2, resp.ByDayOfWeek[0]);   // Monday
        Assert.Equal(1, resp.ByDayOfWeek[6]);   // Sunday
    }

    [Fact]
    public async Task History_WalksYearsNewestFirst_InDescendingOrder()
    {
        var svc = await SetupAsync(
            Gdpr("A", "Old", "spotify:track:old", "2024-12-31T23:00:00Z", 100000),
            Gdpr("A", "Mid", "spotify:track:mid", "2025-01-01T10:00:00Z", 100000),
            Gdpr("A", "New", "spotify:track:new", "2025-06-15T12:00:00Z", 100000));

        var two = await svc.HistoryAsync(2, default);
        Assert.Equal(["New", "Mid"], two.Plays.Select(p => p.TrackName!).ToArray());

        var three = await svc.HistoryAsync(5, default);
        Assert.Equal(["New", "Mid", "Old"], three.Plays.Select(p => p.TrackName!).ToArray());
    }

    [Fact]
    public async Task Milestones_LadderAndAnniversaryWindow()
    {
        var svc = await SetupAsync(
            Gdpr("AnniversaryBand", "T", "spotify:track:1", "2015-08-10T10:00:00Z", 100000),
            Gdpr("JanuaryBand", "T", "spotify:track:2", "2015-01-15T10:00:00Z", 100000),
            Gdpr("AnniversaryBand", "T", "spotify:track:3", "2016-01-01T10:00:00Z", 100000));

        var now = DateTimeOffset.Parse("2026-08-07T00:00:00Z");
        var resp = await svc.MilestonesAsync(now, default);

        Assert.Equal(3, resp.PlayCount);
        Assert.Null(resp.LastMilestone);
        Assert.Equal(1000, resp.NextMilestone);
        Assert.Equal(997, resp.PlaysToNextMilestone);

        var anniversary = Assert.Single(resp.Anniversaries);   // JanuaryBand is months away
        Assert.Equal("AnniversaryBand", anniversary.Name);
        Assert.Equal(11, anniversary.Years);
    }

    [Fact]
    public async Task ExportYear_ReturnsFullFidelityOrderedPlays()
    {
        var svc = await SetupAsync(
            Api("B", "Second", "spotify:track:2", "2024-06-01T10:00:00Z", 200000),
            Gdpr("A", "First", "spotify:track:1", "2024-01-01T10:00:00Z", 100000));

        var resp = await svc.ExportYearAsync(2024, default);

        Assert.Equal(2, resp.Count);
        Assert.Equal("First", resp.Plays[0].TrackName);
        Assert.Equal("gdpr", resp.Plays[0].Source);
        Assert.Equal("api", resp.Plays[1].Source);
        Assert.Equal("spotify:track:2", resp.Plays[1].TrackUri);
    }
}