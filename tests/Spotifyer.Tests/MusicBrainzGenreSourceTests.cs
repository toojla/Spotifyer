using System.Net;
using System.Text;
using Spotifyer.Core.Domain;
using Spotifyer.Core.Enrichment;

namespace Spotifyer.Tests;

public class MusicBrainzGenreSourceTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private static MusicBrainzGenreSource Source(StubHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://musicbrainz.org/") }, TimeSpan.Zero);

    private static Artist ArtistNamed(string name) => new() { Name = name, NameKey = Keys.NameKey(name) };

    [Fact]
    public async Task ExactMatch_ReturnsGenresOrderedByVoteCount_CappedAtFive()
    {
        var handler = new StubHandler(req => req.RequestUri!.PathAndQuery.Contains("query=")
            ? Json("""{"artists":[{"id":"mbid-1","name":"Deep Purple","score":100}]}""")
            : Json("""{"genres":[{"name":"rock","count":14},{"name":"hard rock","count":28},{"name":"heavy metal","count":13},{"name":"progressive rock","count":8},{"name":"blues rock","count":5},{"name":"classic rock","count":3}]}"""));

        var genres = await Source(handler).GetGenresAsync(ArtistNamed("Deep Purple"), default);

        Assert.Equal(["hard rock", "rock", "heavy metal", "progressive rock", "blues rock"], genres);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("mbid-1", handler.Requests[1]);
    }

    [Fact]
    public async Task LowScore_IsRejected_WithoutASecondRequest()
    {
        var handler = new StubHandler(_ => Json("""{"artists":[{"id":"mbid-x","name":"Deep Purple Rain","score":59}]}"""));

        var genres = await Source(handler).GetGenresAsync(ArtistNamed("Deep Purple"), default);

        Assert.Empty(genres);
        Assert.Single(handler.Requests);   // never looked up genres for a bad match
    }

    [Fact]
    public async Task DecentScore_WithDifferentName_IsRejected()
    {
        // 92 is a "strong" score, but the canonical name is a different artist - no guessing.
        var handler = new StubHandler(_ => Json("""{"artists":[{"id":"mbid-x","name":"Purple Deep","score":92}]}"""));

        Assert.Empty(await Source(handler).GetGenresAsync(ArtistNamed("Deep Purple"), default));
    }

    [Fact]
    public async Task DecentScore_WithSameNormalizedName_IsAccepted()
    {
        var handler = new StubHandler(req => req.RequestUri!.PathAndQuery.Contains("query=")
            ? Json("""{"artists":[{"id":"mbid-1","name":"DEEP  Purple","score":92}]}""")
            : Json("""{"genres":[{"name":"hard rock","count":28}]}"""));

        Assert.Equal(["hard rock"], await Source(handler).GetGenresAsync(ArtistNamed("Deep Purple"), default));
    }

    [Fact]
    public async Task QueryEscapesQuotesInArtistNames()
    {
        var handler = new StubHandler(_ => Json("""{"artists":[]}"""));

        await Source(handler).GetGenresAsync(ArtistNamed("The \"Quoted\" Band"), default);

        Assert.Contains(Uri.EscapeDataString("\\\""), handler.Requests[0]);   // quotes escaped inside the Lucene phrase
    }

    [Fact]
    public async Task NoResults_ReturnsEmpty()
    {
        var handler = new StubHandler(_ => Json("""{"artists":[]}"""));
        Assert.Empty(await Source(handler).GetGenresAsync(ArtistNamed("Nobody"), default));
    }
}
