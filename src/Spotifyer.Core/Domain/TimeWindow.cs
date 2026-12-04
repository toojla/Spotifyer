using System.Globalization;

namespace Spotifyer.Core.Domain;

/// <summary>
/// Computes query windows. In v2 a "year" is interpreted in UTC so the CLI and the UTC-running
/// Function always agree (the store partitions plays by UTC year). Documented in status/help.
/// </summary>
public static class TimeWindow
{
    /// <summary>[start, end) ISO-UTC bounds for a calendar year in UTC.</summary>
    public static (string StartUtc, string EndUtc) ForYearUtc(int year) =>
        ($"{year:D4}-01-01T00:00:00Z", $"{year + 1:D4}-01-01T00:00:00Z");

    /// <summary>[start, end) ISO-UTC bounds for one calendar month (1-12) in UTC; December ends at next year's Jan 1.</summary>
    public static (string StartUtc, string EndUtc) ForMonthUtc(int year, int month)
    {
        var start = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
        return (ToUtcIso(start), ToUtcIso(start.AddMonths(1)));
    }

    public static string ToUtcIso(DateTimeOffset when) =>
        when.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    public static int CurrentYearUtc() => DateTimeOffset.UtcNow.Year;
}