using SpotifyAPI.Web;

namespace Spotifyer.Core.Abstractions;

public interface ITokenStore
{
    Task SaveAsync(string clientId, PKCETokenResponse token, CancellationToken ct);

    Task<StoredToken?> LoadAsync(CancellationToken ct);

    Task<bool> ExistsAsync(CancellationToken ct);
}