using System.Globalization;
using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Analytics;

/// <summary>
/// Pure aggregation functions over in-memory play lists (no I/O). AnalyticsService loads
/// year partitions and delegates the math here; unit tests hit these directly.
/// </summary>
public static class Aggregations
{
    /// <summary>Plays with real listened-ms (GDPR source) shorter than this count as skips.</summary>
    public const long SkipThresholdMs = 30_000;

    /// <summary>
    /// Query-time grouping identity for a track: the Spotify URI when present, else
    /// normalized "track|artist". Deliberately NOT in Keys.cs - this is not a storage key
    /// and changing it never affects stored rows.
    /// </summary>
    public static string TrackKey(Play p) =>
        !string.IsNullOrWhiteSpace(p.TrackUri) ? p.TrackUri! : $"{Keys.NameKey(p.TrackName)}|{Keys.NameKey(p.ArtistName)}";

    public static List<TrackAggregate> TopTracks(IReadOnlyCollection<Play> plays, bool byMinutes, int limit) =>
        plays.GroupBy(TrackKey)
            .Select(g => new TrackAggregate(
                g.Select(p => p.TrackName).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? "(unknown track)",
                g.First().ArtistName,
                g.Count(),
                g.Sum(p => p.MsPlayed ?? 0),
                g.Count(p => p.Source == PlaySource.Api)))
            .OrderByDescending(t => byMinutes ? t.TotalMs : t.PlayCount)
            .ThenByDescending(t => byMinutes ? t.PlayCount : t.TotalMs)
            .Take(limit)
            .ToList();

    public static List<ArtistAggregate> ByArtist(IReadOnlyCollection<Play> plays) =>
        plays.GroupBy(p => Keys.NameKey(p.ArtistName))
            .Select(g => new ArtistAggregate(
                g.Key,
                g.First().ArtistName,
                g.Count(),
                g.Sum(p => p.MsPlayed ?? 0),
                g.Count(p => p.Source == PlaySource.Api),
                g.Min(p => p.PlayedAtUtc)!,
                g.Max(p => p.PlayedAtUtc)!))
            .ToList();

    /// <summary>UTC calendar month (1-12) of a play, read straight off its ISO timestamp.</summary>
    public static int MonthOf(Play p) => int.Parse(p.PlayedAtUtc.AsSpan(5, 2), CultureInfo.InvariantCulture);

    /// <summary>The plays in one UTC calendar month (1-12); all of them when month is null.</summary>
    public static IReadOnlyList<Play> InMonth(IReadOnlyList<Play> plays, int? month) =>
        month is int m ? plays.Where(p => MonthOf(p) == m).ToList() : plays;

    public static long[] PlaysByMonth(IReadOnlyCollection<Play> plays)
    {
        var months = new long[12];
        foreach (var p in plays)
            months[MonthOf(p) - 1]++;
        return months;
    }

    /// <summary>Hour-of-day and day-of-week (index 0 = Monday) bins, both UTC.</summary>
    public static (long[] ByHour, long[] ByDayOfWeek) Clock(IReadOnlyCollection<Play> plays)
    {
        var hours = new long[24];
        var days = new long[7];
        foreach (var p in plays)
        {
            var at = ParseUtc(p.PlayedAtUtc);
            hours[at.Hour]++;
            days[((int)at.DayOfWeek + 6) % 7]++;
        }
        return (hours, days);
    }

    /// <summary>Skip stats over plays with real listened-ms (GDPR); API plays are excluded from the denominator.</summary>
    public static (long Eligible, long Skips) SkipStats(IReadOnlyCollection<Play> plays)
    {
        long eligible = 0, skips = 0;
        foreach (var p in plays)
        {
            if (p.Source != PlaySource.Gdpr || p.MsPlayed is not long ms)
                continue;
            eligible++;
            if (ms < SkipThresholdMs)
                skips++;
        }
        return (eligible, skips);
    }

    public static DateTimeOffset ParseUtc(string playedAtUtc) =>
        DateTimeOffset.Parse(playedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}