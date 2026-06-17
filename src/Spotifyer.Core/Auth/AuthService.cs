using SpotifyAPI.Web;
using SpotifyAPI.Web.Auth;
using Spotifyer.Core.Abstractions;

namespace Spotifyer.Core.Auth;

/// <summary>Thrown when Spotify access is needed but no token has been stored yet.</summary>
public sealed class NotAuthenticatedException(string message) : Exception(message);

internal static class SpotifyScopes
{
    public static readonly List<string> Required =
    [
        Scopes.UserReadRecentlyPlayed,
        Scopes.UserTopRead
    ];
}

/// <summary>
/// Interactive OAuth2 PKCE login. Runs on a machine with a browser (the CLI), and RETURNS the token
/// rather than persisting it — the caller forwards it to the Function, which owns storage.
/// </summary>
public sealed class SpotifyLoginFlow
{
    public async Task<StoredToken> LoginAsync(string clientId, int port, CancellationToken ct)
    {
        var (verifier, challenge) = PKCEUtil.GenerateCodes();

        var server = new EmbedIOAuthServer(new Uri($"http://127.0.0.1:{port}/callback"), port);
        var codeReceived = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        server.AuthorizationCodeReceived += async (_, response) =>
        {
            await server.Stop();
            codeReceived.TrySetResult(response.Code);
        };
        server.ErrorReceived += async (_, error, _) =>
        {
            await server.Stop();
            codeReceived.TrySetException(new Exception($"OAuth error: {error}"));
        };

        await server.Start();

        var loginRequest = new LoginRequest(server.BaseUri, clientId, LoginRequest.ResponseType.Code)
        {
            CodeChallengeMethod = "S256",
            CodeChallenge = challenge,
            Scope = SpotifyScopes.Required,
        };
        BrowserUtil.Open(loginRequest.ToUri());
        Console.WriteLine($"Opened your browser to authorize. Listening on http://127.0.0.1:{port}/callback ...");

        using (ct.Register(() => codeReceived.TrySetCanceled(ct)))
        {
            var code = await codeReceived.Task;
            var token = await new OAuthClient().RequestToken(
                new PKCETokenRequest(clientId, code, server.BaseUri, verifier));
            return new StoredToken { ClientId = clientId, Token = token };
        }
    }
}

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

        var authenticator = new PKCEAuthenticator(stored.ClientId, stored.Token);
        authenticator.TokenRefreshed += (_, refreshed) =>
            _ = store.SaveAsync(stored.ClientId, refreshed, CancellationToken.None);

        var config = SpotifyClientConfig.CreateDefault().WithAuthenticator(authenticator);
        return new SpotifyClient(config);
    }
}