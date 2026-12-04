using Microsoft.Extensions.DependencyInjection;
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

    // Regression: the "keep the previous refresh token" fallback read stored.Token.RefreshToken
    // inside TokenRefreshed - but PKCEAuthenticator had already overwritten that very object with
    // the refresh response, so the fallback copied empty onto empty and the token was stranded.
    [Theory]
    [InlineData("""{"access_token":"at-new","token_type":"Bearer","expires_in":3600,"scope":"user-read-recently-played"}""")]
    [InlineData("""{"access_token":"at-new","token_type":"Bearer","expires_in":3600,"scope":"user-read-recently-played","refresh_token":""}""")]
    public async Task Refresh_WithoutRotation_KeepsThePreviousRefreshToken(string refreshResponse)
    {
        var store = StoreWithExpiredToken();
        var http = new FakeSpotifyHttpClient(refreshResponse);

        var client = await new SpotifyClientFactory(store, http).CreateAsync(default);
        await client.UserProfile.Current();

        Assert.Equal(1, http.TokenRequests);
        Assert.Equal(1, store.Saves);
        Assert.Equal("at-new", store.Stored!.Token.AccessToken);
        Assert.Equal("rt-original", store.Stored.Token.RefreshToken);
        Assert.True(store.Stored.CanRefresh);
    }

    [Fact]
    public async Task Refresh_WithRotation_PersistsTheRotatedRefreshToken()
    {
        var store = StoreWithExpiredToken();
        var http = new FakeSpotifyHttpClient(
            """{"access_token":"at-new","token_type":"Bearer","expires_in":3600,"scope":"user-read-recently-played","refresh_token":"rt-rotated"}""");

        var client = await new SpotifyClientFactory(store, http).CreateAsync(default);
        await client.UserProfile.Current();

        Assert.Equal(1, store.Saves);
        Assert.Equal("rt-rotated", store.Stored!.Token.RefreshToken);
    }

    [Fact]
    public void Factory_ResolvesFromDi_WithoutAnHttpClientRegistered()
    {
        // Mirrors the Functions registration: the transport seam must fall back to its default,
        // or the timer sync dies at activation.
        var services = new ServiceCollection();
        services.AddSingleton<ITokenStore, InMemoryTokenStore>();
        services.AddSingleton<SpotifyClientFactory>();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        Assert.NotNull(provider.GetRequiredService<SpotifyClientFactory>());
    }

    private static InMemoryTokenStore StoreWithExpiredToken() => new()
    {
        Stored = new StoredToken
        {
            ClientId = "client",
            Token = new PKCETokenResponse
            {
                AccessToken = "at-old",
                RefreshToken = "rt-original",
                TokenType = "Bearer",
                ExpiresIn = 3600,
                CreatedAt = DateTime.UtcNow.AddHours(-2),
            },
        },
    };
}