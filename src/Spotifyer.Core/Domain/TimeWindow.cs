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

    public static string ToUtcIso(DateTimeOffset when) =>
        when.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    public static int CurrentYearUtc() => DateTimeOffset.UtcNow.Year;
}