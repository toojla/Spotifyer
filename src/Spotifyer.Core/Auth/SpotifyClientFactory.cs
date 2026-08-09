using SpotifyAPI.Web;
using Spotifyer.Core.Abstractions;

namespace Spotifyer.Core.Auth;

/// <summary>
/// Builds a SpotifyClient from a stored token (the Function side), auto-refreshing and writing the
/// rotated token back to the token store - the headless equivalent of v1's local refresh persistence.
/// </summary>
public sealed class SpotifyClientFactory(ITokenStore store)
{
    public async Task<SpotifyClient> CreateAsync(CancellationToken ct)
    {
        var stored = await store.LoadAsync(ct);
        if (stored is null)
            throw new NotAuthenticatedException("No Spotify token stored. Run 'spotifyer login' first.");
        if (string.IsNullOrEmpty(stored.Token.RefreshToken))
            throw new NotAuthenticatedException(
                "The stored Spotify token has no refresh token (a refresh without rotation was persisted verbatim). Run 'spotifyer login' again.");

        var authenticator = new PKCEAuthenticator(stored.ClientId, stored.Token);
        authenticator.TokenRefreshed += (_, refreshed) =>
        {
            // Spotify may omit refresh_token when it doesn't rotate - persisting that verbatim
            // strands us with a token that can never refresh again. Keep the old one.
            if (string.IsNullOrEmpty(refreshed.RefreshToken))
                refreshed.RefreshToken = stored.Token.RefreshToken;

            // Synchronous on purpose: rotated refresh tokens are single-use, and a
            // fire-and-forget save can be discarded when the Flex Consumption instance is
            // torn down right after the response - stranding an already-consumed token.
            store.SaveAsync(stored.ClientId, refreshed, CancellationToken.None).GetAwaiter().GetResult();
        };

        var config = SpotifyClientConfig.CreateDefault().WithAuthenticator(authenticator);
        return new SpotifyClient(config);
    }
}