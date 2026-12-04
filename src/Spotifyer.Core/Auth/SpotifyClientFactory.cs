using SpotifyAPI.Web;
using SpotifyAPI.Web.Http;
using Spotifyer.Core.Abstractions;

namespace Spotifyer.Core.Auth;

/// <summary>
/// Builds a SpotifyClient from a stored token (the Function side), auto-refreshing and writing the
/// rotated token back to the token store - the headless equivalent of v1's local refresh persistence.
/// </summary>
/// <param name="httpClient">Transport override for tests; null (the DI default) uses the library's real HTTP client.</param>
public sealed class SpotifyClientFactory(ITokenStore store, IHTTPClient? httpClient = null)
{
    public async Task<SpotifyClient> CreateAsync(CancellationToken ct)
    {
        var stored = await store.LoadAsync(ct);
        if (stored is null)
            throw new NotAuthenticatedException("No Spotify token stored. Run 'spotifyer login' first.");
        if (!stored.CanRefresh)
            throw new NotAuthenticatedException(
                "The stored Spotify token has no refresh token (a refresh without rotation was persisted verbatim). Run 'spotifyer login' again.");

        // Capture this BEFORE the authenticator exists: PKCEAuthenticator writes each refresh
        // response into the token object it was handed (stored.Token) before raising
        // TokenRefreshed, so inside the handler stored.Token.RefreshToken is already the
        // response's - possibly empty - value and can't serve as the fallback.
        var currentRefreshToken = stored.Token.RefreshToken;
        var authenticator = new PKCEAuthenticator(stored.ClientId, stored.Token);
        authenticator.TokenRefreshed += (_, refreshed) =>
        {
            // Spotify may omit refresh_token when it doesn't rotate - persisting that verbatim
            // strands us with a token that can never refresh again. Keep the current one.
            if (string.IsNullOrEmpty(refreshed.RefreshToken))
                refreshed.RefreshToken = currentRefreshToken;
            currentRefreshToken = refreshed.RefreshToken;

            // Synchronous on purpose: rotated refresh tokens are single-use, and a
            // fire-and-forget save can be discarded when the Flex Consumption instance is
            // torn down right after the response - stranding an already-consumed token.
            store.SaveAsync(stored.ClientId, refreshed, CancellationToken.None).GetAwaiter().GetResult();
        };

        var config = SpotifyClientConfig.CreateDefault().WithAuthenticator(authenticator);
        if (httpClient is not null)
            config = config.WithHTTPClient(httpClient);
        return new SpotifyClient(config);
    }
}