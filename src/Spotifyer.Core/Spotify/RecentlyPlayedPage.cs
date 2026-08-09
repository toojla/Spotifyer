using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Spotify;

/// <summary>One page of recently-played plays plus the cursor to advance from.</summary>
public sealed record RecentlyPlayedPage(IReadOnlyList<Play> Plays, long? MaxPlayedAtMs);