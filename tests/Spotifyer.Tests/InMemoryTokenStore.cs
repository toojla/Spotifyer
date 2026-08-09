using Spotifyer.Core.Abstractions;

namespace Spotifyer.Tests;

public sealed class InMemoryTokenStore : ITokenStore
{
    public StoredToken? Stored { get; set; }
    public int Saves { get; private set; }

    public Task SaveAsync(string clientId, SpotifyAPI.Web.PKCETokenResponse token, CancellationToken ct)
    {
        Stored = new StoredToken { ClientId = clientId, Token = token };
        Saves++;
        return Task.CompletedTask;
    }

    public Task<StoredToken?> LoadAsync(CancellationToken ct) => Task.FromResult(Stored);

    public Task<bool> ExistsAsync(CancellationToken ct) => Task.FromResult(Stored is not null);
}