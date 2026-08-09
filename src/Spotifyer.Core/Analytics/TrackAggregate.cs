namespace Spotifyer.Core.Analytics;

/// <summary>A track grouped across plays (query-time identity, see <see cref="Aggregations.TrackKey"/>).</summary>
public sealed record TrackAggregate(string Track, string Artist, long PlayCount, long TotalMs, long ApiPlayCount);