using System.Globalization;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Contracts;
using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Analytics;

/// <summary>
/// Read-only analytics over the stores: loads whole UTC-year partitions (the sanctioned
/// personal-scale pattern) and delegates the math to <see cref="Aggregations"/>. Returns the
/// shared contract DTOs so the Function endpoints stay thin.
/// </summary>
public sealed class AnalyticsService(IPlayStore plays, IArtistStore artists, IStatsStore stats)
{
    private static readonly long[] MilestoneLadder =
        [1_000, 5_000, 10_000, 25_000, 50_000, 100_000, 150_000, 200_000, 250_000, 500_000, 1_000_000];

    /// <param name="month">UTC calendar month (1-12) within <paramref name="year"/>; null ranks the whole year.</param>
    public async Task<TopTracksResponse> TopTracksAsync(int year, int? month, bool byMinutes, int limit, CancellationToken ct)
    {
        var periodPlays = Aggregations.InMonth(await plays.GetYearAsync(year, ct), month);
        var tracks = Aggregations.TopTracks(periodPlays, byMinutes, limit);
        return new TopTracksResponse
        {
            Year = year,
            Month = month,
            By = byMinutes ? "minutes" : "plays",
            MinutesApproxWarning = byMinutes && tracks.Any(t => t.ApiPlayCount > 0),
            Tracks = tracks.Select(ToDto).ToList(),
        };
    }

    public async Task<WrappedResponse> WrappedAsync(int year, CancellationToken ct)
    {
        var yearPlays = await plays.GetYearAsync(year, ct);
        var (start, end) = TimeWindow.ForYearUtc(year);
        var newArtists = await artists.FirstSeenBetweenAsync(start, end, null, ct);

        var byArtist = Aggregations.ByArtist(yearPlays);
        var topArtist = byArtist.OrderByDescending(a => a.PlayCount).ThenByDescending(a => a.TotalMs).FirstOrDefault();
        var topTrack = Aggregations.TopTracks(yearPlays, byMinutes: false, 1).FirstOrDefault();
        var (eligible, skips) = Aggregations.SkipStats(yearPlays);
        var apiPlays = yearPlays.Count(p => p.Source == PlaySource.Api);

        return new WrappedResponse
        {
            Year = year,
            TotalPlays = yearPlays.Count,
            TotalMinutes = yearPlays.Sum(p => p.MsPlayed ?? 0) / 60000,
            MinutesApproxWarning = apiPlays > 0,
            DistinctArtists = byArtist.Count,
            DistinctTracks = yearPlays.Select(Aggregations.TrackKey).Distinct().Count(),
            NewArtistCount = newArtists.Count,
            TopArtist = topArtist is null ? null : ToRanking(topArtist),
            TopTrack = topTrack is null ? null : ToDto(topTrack),
            PlaysByMonth = Aggregations.PlaysByMonth(yearPlays),
            ApiPlayCount = apiPlays,
            GdprPlayCount = yearPlays.Count - apiPlays,
            SkipEligiblePlays = eligible,
            SkipRatePercent = eligible == 0 ? null : Math.Round(100.0 * skips / eligible, 1),
        };
    }

    /// <summary>Null when the artist is unknown (endpoint turns that into a 404).</summary>
    public async Task<ArtistDetailResponse?> ArtistDetailAsync(string name, CancellationToken ct)
    {
        var nameKey = Keys.NameKey(name);
        var artist = await artists.GetByNameKeyAsync(nameKey, ct);
        if (artist is null)
            return null;

        var years = new List<ArtistYearDto>();
        var allPlays = new List<Play>();
        if (await YearRangeAsync(ct) is (int first, int last))
        {
            for (var year = first; year <= last; year++)
            {
                ct.ThrowIfCancellationRequested();
                var mine = (await plays.GetYearAsync(year, ct))
                    .Where(p => Keys.NameKey(p.ArtistName) == nameKey)
                    .ToList();
                if (mine.Count == 0)
                    continue;
                allPlays.AddRange(mine);
                years.Add(new ArtistYearDto
                {
                    Year = year,
                    PlayCount = mine.Count,
                    Minutes = mine.Sum(p => p.MsPlayed ?? 0) / 60000,
                    ApiPlayCount = mine.Count(p => p.Source == PlaySource.Api),
                    GdprPlayCount = mine.Count(p => p.Source == PlaySource.Gdpr),
                });
            }
        }

        return new ArtistDetailResponse
        {
            Name = artist.Name,
            SpotifyId = artist.SpotifyId,
            FirstSeenUtc = artist.FirstSeenUtc,
            Genres = artist.Genres,
            TotalPlays = allPlays.Count,
            TotalMinutes = allPlays.Sum(p => p.MsPlayed ?? 0) / 60000,
            MinutesApproxWarning = allPlays.Any(p => p.Source == PlaySource.Api),
            Years = years,
            TopTracks = Aggregations.TopTracks(allPlays, byMinutes: false, 10).Select(ToDto).ToList(),
        };
    }

    public async Task<CompareResponse> CompareAsync(int yearA, int yearB, int limit, CancellationToken ct)
    {
        var playsA = await plays.GetYearAsync(yearA, ct);
        var playsB = await plays.GetYearAsync(yearB, ct);
        var a = Aggregations.ByArtist(playsA).ToDictionary(x => x.NameKey);
        var b = Aggregations.ByArtist(playsB).ToDictionary(x => x.NameKey);

        return new CompareResponse
        {
            A = Side(yearA, playsA, a.Count),
            B = Side(yearB, playsB, b.Count),
            SharedArtistCount = b.Keys.Count(a.ContainsKey),
            NewInB = b.Values.Where(x => !a.ContainsKey(x.NameKey))
                .OrderByDescending(x => x.PlayCount).Take(limit).Select(ToRanking).ToList(),
            DroppedFromA = a.Values.Where(x => !b.ContainsKey(x.NameKey))
                .OrderByDescending(x => x.PlayCount).Take(limit).Select(ToRanking).ToList(),
            Shared = b.Values.Where(x => a.ContainsKey(x.NameKey))
                .OrderByDescending(x => x.PlayCount).Take(limit).Select(ToRanking).ToList(),
        };

        static YearSideDto Side(int year, IReadOnlyList<Play> p, int distinctArtists) => new()
        {
            Year = year,
            Plays = p.Count,
            Minutes = p.Sum(x => x.MsPlayed ?? 0) / 60000,
            DistinctArtists = distinctArtists,
        };
    }

    public async Task<ForgottenResponse> ForgottenAsync(int minPlays, int limit, DateTimeOffset nowUtc, CancellationToken ct)
    {
        var cutoffUtc = TimeWindow.ToUtcIso(nowUtc.AddMonths(-12));
        var acc = new Dictionary<string, ForgottenAcc>();

        if (await YearRangeAsync(ct) is (int first, int last))
        {
            for (var year = first; year <= last; year++)
            {
                foreach (var artist in Aggregations.ByArtist(await plays.GetYearAsync(year, ct)))
                {
                    if (!acc.TryGetValue(artist.NameKey, out var entry))
                        acc[artist.NameKey] = entry = new ForgottenAcc();
                    entry.Name = artist.Name;
                    entry.TotalPlays += artist.PlayCount;
                    if (artist.PlayCount > entry.PeakYearPlays)
                    {
                        entry.PeakYearPlays = artist.PlayCount;
                        entry.PeakYear = year;
                    }
                    if (string.Compare(artist.LastPlayedUtc, entry.LastPlayedUtc, StringComparison.Ordinal) > 0)
                        entry.LastPlayedUtc = artist.LastPlayedUtc;
                }
            }
        }

        return new ForgottenResponse
        {
            CutoffUtc = cutoffUtc,
            MinPlays = minPlays,
            Artists = acc.Values
                .Where(e => e.PeakYearPlays >= minPlays && string.Compare(e.LastPlayedUtc, cutoffUtc, StringComparison.Ordinal) < 0)
                .OrderByDescending(e => e.PeakYearPlays)
                .Take(limit)
                .Select(e => new ForgottenArtistDto
                {
                    Name = e.Name,
                    PeakYear = e.PeakYear,
                    PeakYearPlays = e.PeakYearPlays,
                    TotalPlays = e.TotalPlays,
                    LastPlayedUtc = e.LastPlayedUtc,
                })
                .ToList(),
        };
    }

    public async Task<ClockResponse> ClockAsync(int year, CancellationToken ct)
    {
        var yearPlays = await plays.GetYearAsync(year, ct);
        var (byHour, byDayOfWeek) = Aggregations.Clock(yearPlays);
        var apiPlays = yearPlays.Count(p => p.Source == PlaySource.Api);
        return new ClockResponse
        {
            Year = year,
            TotalPlays = yearPlays.Count,
            ByHour = byHour,
            ByDayOfWeek = byDayOfWeek,
            ApiPlayCount = apiPlays,
            GdprPlayCount = yearPlays.Count - apiPlays,
        };
    }

    public async Task<HistoryResponse> HistoryAsync(int limit, CancellationToken ct)
    {
        var collected = new List<Play>();
        if (await YearRangeAsync(ct) is (int first, int last))
        {
            // Years walked newest-first, each internally sorted desc -> overall desc order.
            for (var year = last; year >= first && collected.Count < limit; year--)
                collected.AddRange((await plays.GetYearAsync(year, ct))
                    .OrderByDescending(p => p.PlayedAtUtc, StringComparer.Ordinal));
        }
        return new HistoryResponse { Plays = collected.Take(limit).Select(ToPlayDto).ToList() };
    }

    public async Task<MilestonesResponse> MilestonesAsync(DateTimeOffset nowUtc, CancellationToken ct)
    {
        var s = await stats.GetAsync(ct);
        var all = await artists.GetAllAsync(ct);

        var last = MilestoneLadder.Where(m => m <= s.PlayCount).Cast<long?>().Max();
        var next = MilestoneLadder.Where(m => m > s.PlayCount).Cast<long?>().Min();

        var anniversaries = new List<AnniversaryDto>();
        foreach (var artist in all)
        {
            if (!DateTimeOffset.TryParse(artist.FirstSeenUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var firstSeen))
                continue;

            // Check the anniversary occurrence in the current and adjacent years so the
            // +/-7 day window works across year boundaries (and Feb 29 clamps safely).
            for (var year = nowUtc.Year - 1; year <= nowUtc.Year + 1; year++)
            {
                var years = year - firstSeen.Year;
                if (years < 1)
                    continue;
                var day = Math.Min(firstSeen.Day, DateTime.DaysInMonth(year, firstSeen.Month));
                var anniversary = new DateTimeOffset(new DateTime(year, firstSeen.Month, day, 0, 0, 0, DateTimeKind.Utc));
                if (Math.Abs((anniversary - nowUtc).TotalDays) <= 7)
                {
                    anniversaries.Add(new AnniversaryDto { Name = artist.Name, FirstSeenUtc = artist.FirstSeenUtc, Years = years });
                    break;
                }
            }
        }

        var yearsOfData = 0.0;
        if (s.EarliestPlayUtc is not null && s.LatestPlayUtc is not null)
            yearsOfData = Math.Round(
                (Aggregations.ParseUtc(s.LatestPlayUtc) - Aggregations.ParseUtc(s.EarliestPlayUtc)).TotalDays / 365.25, 1);

        return new MilestonesResponse
        {
            PlayCount = s.PlayCount,
            LastMilestone = last,
            NextMilestone = next,
            PlaysToNextMilestone = next is long n ? n - s.PlayCount : null,
            EarliestPlayUtc = s.EarliestPlayUtc,
            LatestPlayUtc = s.LatestPlayUtc,
            YearsOfData = yearsOfData,
            ArtistCount = s.ArtistCount,
            Anniversaries = anniversaries.OrderByDescending(x => x.Years).Take(15).ToList(),
        };
    }

    /// <param name="month">UTC calendar month (1-12) within <paramref name="year"/>; null ranks the whole year.</param>
    public async Task<TopGenresResponse> TopGenresAsync(int year, int? month, bool byMinutes, int limit, CancellationToken ct)
    {
        var periodPlays = Aggregations.InMonth(await plays.GetYearAsync(year, ct), month);
        var artistsByKey = (await artists.GetAllAsync(ct)).ToDictionary(a => a.NameKey);

        long coveredPlays = 0;
        var byGenre = new Dictionary<string, (long Plays, long Ms, HashSet<string> Artists)>();

        foreach (var artistAgg in Aggregations.ByArtist(periodPlays))
        {
            if (!artistsByKey.TryGetValue(artistAgg.NameKey, out var artist) || artist.Genres.Count == 0)
                continue;
            coveredPlays += artistAgg.PlayCount;
            foreach (var genre in artist.Genres)
            {
                if (!byGenre.TryGetValue(genre, out var g))
                    g = (0, 0, new HashSet<string>());
                // Full credit to every genre of the artist - overlap is intended ("X% of my
                // listening touched metal"), so percentages across genres don't sum to 100.
                g.Plays += artistAgg.PlayCount;
                g.Ms += artistAgg.TotalMs;
                g.Artists.Add(artistAgg.NameKey);
                byGenre[genre] = g;
            }
        }

        return new TopGenresResponse
        {
            Year = year,
            Month = month,
            By = byMinutes ? "minutes" : "plays",
            TotalPlays = periodPlays.Count,
            CoveredPlays = coveredPlays,
            CoveragePercent = periodPlays.Count == 0 ? 0 : Math.Round(100.0 * coveredPlays / periodPlays.Count, 1),
            MinutesApproxWarning = byMinutes && periodPlays.Any(p => p.Source == PlaySource.Api),
            Genres = byGenre
                .Select(kv => new GenreRankingDto
                {
                    Genre = kv.Key,
                    PlayCount = kv.Value.Plays,
                    Minutes = kv.Value.Ms / 60000,
                    ArtistCount = kv.Value.Artists.Count,
                })
                .OrderByDescending(g => byMinutes ? g.Minutes : g.PlayCount)
                .ThenByDescending(g => byMinutes ? g.PlayCount : g.Minutes)
                .Take(limit)
                .ToList(),
        };
    }

    public async Task<ExportResponse> ExportYearAsync(int year, CancellationToken ct)
    {
        var yearPlays = (await plays.GetYearAsync(year, ct))
            .OrderBy(p => p.PlayedAtUtc, StringComparer.Ordinal)
            .Select(ToPlayDto)
            .ToList();
        return new ExportResponse { Year = year, Count = yearPlays.Count, Plays = yearPlays };
    }

    private async Task<(int First, int Last)?> YearRangeAsync(CancellationToken ct)
    {
        var s = await stats.GetAsync(ct);
        if (s.EarliestPlayUtc is null || s.LatestPlayUtc is null)
            return null;
        return (int.Parse(s.EarliestPlayUtc[..4], CultureInfo.InvariantCulture),
                int.Parse(s.LatestPlayUtc[..4], CultureInfo.InvariantCulture));
    }

    private static TrackRankingDto ToDto(TrackAggregate t) =>
        new() { Track = t.Track, Artist = t.Artist, PlayCount = t.PlayCount, Minutes = t.TotalMs / 60000, ApiPlayCount = t.ApiPlayCount };

    private static RankingDto ToRanking(ArtistAggregate a) =>
        new() { Name = a.Name, PlayCount = a.PlayCount, Minutes = a.TotalMs / 60000, ApiPlayCount = a.ApiPlayCount };

    private static PlayDto ToPlayDto(Play p) => new()
    {
        PlayedAtUtc = p.PlayedAtUtc,
        ArtistName = p.ArtistName,
        TrackName = p.TrackName,
        TrackUri = p.TrackUri,
        AlbumName = p.AlbumName,
        MsPlayed = p.MsPlayed,
        SpotifyArtistId = p.SpotifyArtistId,
        Source = p.Source.ToDbValue(),
    };

    private sealed class ForgottenAcc
    {
        public string Name = "";
        public int PeakYear;
        public long PeakYearPlays;
        public long TotalPlays;
        public string LastPlayedUtc = "";
    }
}