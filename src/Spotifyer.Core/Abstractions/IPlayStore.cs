using Spotifyer.Core.Domain;

namespace Spotifyer.Core.Abstractions;

public interface IPlayStore
{
    /// <summary>Insert one play; returns false if it deduped (natural key already present).</summary>
    Task<bool> TryInsertAsync(Play play, string naturalKey, CancellationToken ct);

    Task<IReadOnlyList<ArtistRanking>> TopArtistsAsync(int year, bool byMinutes, int limit, CancellationToken ct);

    /// <summary>All plays in one UTC-year partition (tens of thousands of rows; in-memory is fine at personal scale).</summary>
    Task<IReadOnlyList<Play>> GetYearAsync(int year, CancellationToken ct);
}