using System.Net;
using SpotifyAPI.Web.Http;

namespace Spotifyer.Tests;

/// <summary>
/// Stands in for Spotify's HTTP transport: the token endpoint answers with a canned refresh
/// response, every Web API call with an empty JSON object.
/// </summary>
public sealed class FakeSpotifyHttpClient(string tokenResponseJson) : IHTTPClient
{
    public int TokenRequests { get; private set; }

    public Task<IResponse> DoRequest(IRequest request, CancellationToken cancel)
    {
        var isTokenEndpoint = request.Endpoint.IsAbsoluteUri && request.Endpoint.Host == "accounts.spotify.com";
        if (isTokenEndpoint)
            TokenRequests++;

        IResponse response = new Response(new Dictionary<string, string>())
        {
            Body = isTokenEndpoint ? tokenResponseJson : "{}",
            StatusCode = HttpStatusCode.OK,
            ContentType = "application/json",
        };
        return Task.FromResult(response);
    }

    public void SetRequestTimeout(TimeSpan timeout) { }

    public void Dispose() { }
}