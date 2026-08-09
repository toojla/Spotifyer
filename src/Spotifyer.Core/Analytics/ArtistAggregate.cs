namespace Spotifyer.Core.Analytics;

/// <summary>An artist grouped across plays within some window.</summary>
public sealed record ArtistAggregate(string NameKey, string Name, long PlayCount, long TotalMs, long ApiPlayCount, string FirstPlayedUtc, string LastPlayedUtc);