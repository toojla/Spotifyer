using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Spotifyer.Core.Domain;

/// <summary>
/// Deterministic normalization + the play dedup natural key. Centralized so the importer
/// and the API sync produce identical keys for the same logical artist / listen.
/// </summary>
public static class Keys
{
    /// <summary>
    /// Normalize an artist (or track) name for matching: trim, lowercase, collapse whitespace,
    /// then escape characters Azure Table Storage forbids in keys (the result is used as the
    /// artists RowKey — "Therapy?" or "AC/DC" would otherwise fail every write).
    /// </summary>
    public static string NameKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var collapsed = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return EscapeForKey(collapsed.ToLowerInvariant());
    }

    // Azure Table keys forbid '/', '\', '#', '?' and control chars (U+0000-001F, U+007F-009F);
    // escape those as %xx. '%' itself is deliberately NOT escaped: names containing a forbidden
    // char could never be stored before, so escaping only creates keys that never existed, while
    // every previously-storable key stays byte-identical - existing rows keep deduping (see
    // CLAUDE.md invariant 2). The theoretical "ac%2fdc" vs "AC/DC" collision is acceptable at
    // personal scale.
    private static string EscapeForKey(string value)
    {
        StringBuilder? sb = null;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c is '/' or '\\' or '#' or '?' || char.IsControl(c))
            {
                sb ??= new StringBuilder(value.Length + 8).Append(value, 0, i);
                sb.Append('%').Append(((int)c).ToString("x2"));
            }
            else
            {
                sb?.Append(c);
            }
        }
        return sb?.ToString() ?? value;
    }

    /// <summary>ISO8601 UTC string truncated to whole seconds (matches API + GDPR granularity).</summary>
    public static string TruncateToSecondUtc(DateTimeOffset when)
    {
        var utc = when.ToUniversalTime();
        var truncated = new DateTimeOffset(
            utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, utc.Second, TimeSpan.Zero);
        return truncated.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Stable dedup key: played-at second + track identity (uri preferred, else track name) + artist.
    /// Collapses repeated syncs, re-imports, and API/import overlap to a single play row.
    /// </summary>
    public static string NaturalKey(string playedAtSecondUtc, string? trackUri, string? trackName, string artistNameKey)
    {
        var trackIdentity = !string.IsNullOrWhiteSpace(trackUri) ? trackUri! : NameKey(trackName);
        var raw = $"{playedAtSecondUtc}|{trackIdentity}|{artistNameKey}";
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}