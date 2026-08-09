using SpotifyAPI.Web;

namespace Spotifyer.Core.Auth;

internal static class SpotifyScopes
{
    public static readonly List<string> Required =
    [
        Scopes.UserReadRecentlyPlayed,
        Scopes.UserTopRead
    ];
}