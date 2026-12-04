using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Abstractions;

public interface IPlayStore
{
    /// <summary>Insert one play; returns false if it deduped (natural key already present).</summary>
    Task<bool> TryInsertAsync(Play play, string naturalKey, CancellationToken ct);

    /// <summary>Artist rankings for one UTC year, or only one UTC calendar month (1-12) of it when <paramref name="month"/> is set.</summary>
    Task<IReadOnlyList<ArtistRanking>> TopArtistsAsync(int year, int? month, bool byMinutes, int limit, CancellationToken ct);

    /// <summary>All plays in one UTC-year partition (tens of thousands of rows; in-memory is fine at personal scale).</summary>
    Task<IReadOnlyList<Play>> GetYearAsync(int year, CancellationToken ct);
}