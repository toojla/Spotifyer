using SpotifyAPI.Web;

namespace Spotifyer.Core.Contracts;

/// <summary>Shapes exchanged between the CLI and the Function HTTP endpoints (shared so they can't drift).</summary>

public sealed class TokenRequest
{
    public string ClientId { get; set; } = "";
    public PKCETokenResponse Token { get; set; } = default!;
}

public sealed class IngestResponse
{
    public int Inserted { get; set; }
    public int Deduped { get; set; }
    public int Total => Inserted + Deduped;
}

public sealed class StatusResponse
{
    public long ArtistCount { get; set; }
    public long PlayCount { get; set; }
    public long ApiPlayCount { get; set; }
    public long GdprPlayCount { get; set; }
    public string? EarliestPlayUtc { get; set; }
    public string? LatestPlayUtc { get; set; }
    public string? LastRunUtc { get; set; }
    public string? PrevRunUtc { get; set; }
    public long? LastAfterMs { get; set; }

    /// <summary>True only when a stored token can still refresh headlessly; one stranded without a refresh token counts as logged out.</summary>
    public bool LoggedIn { get; set; }
    public bool TokenExpired { get; set; }

    /// <summary>Artists whose genre lookup found at least one genre.</summary>
    public long GenreMatchedArtists { get; set; }

    /// <summary>Artists already checked against the genre source (matched or not).</summary>
    public long GenreCheckedArtists { get; set; }

    /// <summary>Artists not yet checked - what 'spotifyer enrich' still has to do.</summary>
    public long GenrePendingArtists { get; set; }
}

public sealed class NewArtistDto
{
    public string Name { get; set; } = "";
    public string FirstSeenUtc { get; set; } = "";
}

public sealed class NewArtistsResponse
{
    public string Heading { get; set; } = "";
    public List<NewArtistDto> Artists { get; set; } = new();
}

public sealed class RankingDto
{
    public string Name { get; set; } = "";
    public long PlayCount { get; set; }
    public long Minutes { get; set; }
    public long ApiPlayCount { get; set; }
}

public sealed class TopResponse
{
    public int Year { get; set; }

    /// <summary>UTC calendar month (1-12) the ranking covers; null means the whole year.</summary>
    public int? Month { get; set; }

    public string By { get; set; } = "plays";
    public bool MinutesApproxWarning { get; set; }
    public List<RankingDto> Artists { get; set; } = new();
}

public sealed class SyncResponse
{
    public int Pages { get; set; }
    public int Inserted { get; set; }
    public int Deduped { get; set; }
    public long? CursorMs { get; set; }
}

public sealed class TrackRankingDto
{
    public string Track { get; set; } = "";
    public string Artist { get; set; } = "";
    public long PlayCount { get; set; }
    public long Minutes { get; set; }
    public long ApiPlayCount { get; set; }
}

public sealed class TopTracksResponse
{
    public int Year { get; set; }

    /// <summary>UTC calendar month (1-12) the ranking covers; null means the whole year.</summary>
    public int? Month { get; set; }

    public string By { get; set; } = "plays";
    public bool MinutesApproxWarning { get; set; }
    public List<TrackRankingDto> Tracks { get; set; } = new();
}

public sealed class WrappedResponse
{
    public int Year { get; set; }
    public long TotalPlays { get; set; }
    public long TotalMinutes { get; set; }
    public bool MinutesApproxWarning { get; set; }
    public long DistinctArtists { get; set; }
    public long DistinctTracks { get; set; }
    public long NewArtistCount { get; set; }
    public RankingDto? TopArtist { get; set; }
    public TrackRankingDto? TopTrack { get; set; }
    public long[] PlaysByMonth { get; set; } = new long[12];
    public long ApiPlayCount { get; set; }
    public long GdprPlayCount { get; set; }

    /// <summary>Null when the year has no GDPR plays (API plays carry no listened-time, so no skip data).</summary>
    public double? SkipRatePercent { get; set; }

    public long SkipEligiblePlays { get; set; }
}

public sealed class ArtistYearDto
{
    public int Year { get; set; }
    public long PlayCount { get; set; }
    public long Minutes { get; set; }
    public long ApiPlayCount { get; set; }
    public long GdprPlayCount { get; set; }
}

public sealed class ArtistDetailResponse
{
    public string Name { get; set; } = "";
    public string? SpotifyId { get; set; }
    public string FirstSeenUtc { get; set; } = "";
    public long TotalPlays { get; set; }
    public long TotalMinutes { get; set; }
    public bool MinutesApproxWarning { get; set; }
    public List<string> Genres { get; set; } = new();
    public List<ArtistYearDto> Years { get; set; } = new();
    public List<TrackRankingDto> TopTracks { get; set; } = new();
}

public sealed class YearSideDto
{
    public int Year { get; set; }
    public long Plays { get; set; }
    public long Minutes { get; set; }
    public long DistinctArtists { get; set; }
}

public sealed class CompareResponse
{
    public YearSideDto A { get; set; } = new();
    public YearSideDto B { get; set; } = new();
    public long SharedArtistCount { get; set; }
    public List<RankingDto> NewInB { get; set; } = new();
    public List<RankingDto> DroppedFromA { get; set; } = new();
    public List<RankingDto> Shared { get; set; } = new();
}

public sealed class ForgottenArtistDto
{
    public string Name { get; set; } = "";
    public int PeakYear { get; set; }
    public long PeakYearPlays { get; set; }
    public long TotalPlays { get; set; }
    public string LastPlayedUtc { get; set; } = "";
}

public sealed class ForgottenResponse
{
    public string CutoffUtc { get; set; } = "";
    public int MinPlays { get; set; }
    public List<ForgottenArtistDto> Artists { get; set; } = new();
}

public sealed class ClockResponse
{
    public int Year { get; set; }
    public long TotalPlays { get; set; }
    public long[] ByHour { get; set; } = new long[24];

    /// <summary>Index 0 = Monday (through 6 = Sunday), matching the CLI labels.</summary>
    public long[] ByDayOfWeek { get; set; } = new long[7];

    public long GdprPlayCount { get; set; }
    public long ApiPlayCount { get; set; }
}

/// <summary>Full-fidelity play row; shared by history and export.</summary>
public sealed class PlayDto
{
    public string PlayedAtUtc { get; set; } = "";
    public string ArtistName { get; set; } = "";
    public string? TrackName { get; set; }
    public string? TrackUri { get; set; }
    public string? AlbumName { get; set; }
    public long? MsPlayed { get; set; }
    public string? SpotifyArtistId { get; set; }
    public string Source { get; set; } = "";   // "api" | "gdpr"
}

public sealed class HistoryResponse
{
    public List<PlayDto> Plays { get; set; } = new();
}

public sealed class AnniversaryDto
{
    public string Name { get; set; } = "";
    public string FirstSeenUtc { get; set; } = "";
    public int Years { get; set; }
}

public sealed class MilestonesResponse
{
    public long PlayCount { get; set; }
    public long? LastMilestone { get; set; }
    public long? NextMilestone { get; set; }
    public long? PlaysToNextMilestone { get; set; }
    public string? EarliestPlayUtc { get; set; }
    public string? LatestPlayUtc { get; set; }
    public double YearsOfData { get; set; }
    public long ArtistCount { get; set; }
    public List<AnniversaryDto> Anniversaries { get; set; } = new();
}

public sealed class ExportResponse
{
    public int Year { get; set; }
    public int Count { get; set; }
    public List<PlayDto> Plays { get; set; } = new();
}

public sealed class EnrichResponse
{
    public int Candidates { get; set; }
    public int Updated { get; set; }
    public int WithGenres { get; set; }
    public int WithoutGenres { get; set; }

    /// <summary>Artists still pending after this run (each run is capped; the CLI loops until 0).</summary>
    public int Remaining { get; set; }

    public long ArtistsTotal { get; set; }
    public long ArtistsEnriched { get; set; }
    public double CoveragePercent { get; set; }
}

public sealed class GenreRankingDto
{
    public string Genre { get; set; } = "";
    public long PlayCount { get; set; }
    public long Minutes { get; set; }
    public long ArtistCount { get; set; }
}

public sealed class TopGenresResponse
{
    public int Year { get; set; }

    /// <summary>UTC calendar month (1-12) the ranking covers; null means the whole year.</summary>
    public int? Month { get; set; }

    public string By { get; set; } = "plays";
    public long TotalPlays { get; set; }
    public long CoveredPlays { get; set; }
    public double CoveragePercent { get; set; }
    public bool MinutesApproxWarning { get; set; }

    /// <summary>Plays are credited in full to every genre of the artist, so genres overlap by design.</summary>
    public List<GenreRankingDto> Genres { get; set; } = new();
}