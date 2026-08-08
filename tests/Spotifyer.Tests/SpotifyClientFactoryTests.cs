using SpotifyAPI.Web;
using Spotifyer.Core.Abstractions;
using Spotifyer.Core.Auth;

namespace Spotifyer.Tests;

public class SpotifyClientFactoryTests
{
    [Fact]
    public async Task CreateAsync_Throws_WhenNoTokenStored()
    {
        var factory = new SpotifyClientFactory(new InMemoryTokenStore());
        await Assert.ThrowsAsync<NotAuthenticatedException>(() => factory.CreateAsync(default));
    }

    [Fact]
    public async Task CreateAsync_Throws_WhenStoredTokenHasNoRefreshToken()
    {
        // Regression: a refresh response without rotation was once persisted verbatim,
        // stranding a token that could never refresh again (500s on every Spotify call).
        var store = new InMemoryTokenStore
        {
            Stored = new StoredToken
            {
                ClientId = "client",
                Token = new PKCETokenResponse { AccessToken = "at", RefreshToken = "", TokenType = "Bearer", ExpiresIn = 3600 },
            },
        };

        var ex = await Assert.ThrowsAsync<NotAuthenticatedException>(() => new SpotifyClientFactory(store).CreateAsync(default));
        Assert.Contains("spotifyer login", ex.Message);
    }

    [Fact]
    public async Task CreateAsync_Succeeds_WithACompleteToken()
    {
        var store = new InMemoryTokenStore
        {
            Stored = new StoredToken
            {
                ClientId = "client",
                Token = new PKCETokenResponse { AccessToken = "at", RefreshToken = "rt", TokenType = "Bearer", ExpiresIn = 3600 },
            },
        };

        var client = await new SpotifyClientFactory(store).CreateAsync(default);
        Assert.NotNull(client);
    }
}
