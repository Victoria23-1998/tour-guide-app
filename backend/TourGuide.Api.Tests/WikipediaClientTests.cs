using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Tests;

public class WikipediaClientTests
{
    private const string GeoSearchJson = """
        {
          "batchcomplete": "",
          "query": {
            "geosearch": [
              { "pageid": 2, "ns": 0, "title": "Far Place", "lat": 40.42, "lon": -3.70, "dist": 450.5, "primary": "" },
              { "pageid": 1, "ns": 0, "title": "Sol (Madrid)", "lat": 40.4169, "lon": -3.7035, "dist": 25.1, "primary": "" }
            ]
          }
        }
        """;

    // Only page 1 has a Spanish article.
    private const string LangLinksJson = """
        {
          "batchcomplete": true,
          "query": { "pages": [
            { "pageid": 1, "ns": 0, "title": "Sol (Madrid)", "langlinks": [ { "lang": "es", "title": "Puerta del Sol" } ] },
            { "pageid": 2, "ns": 0, "title": "Far Place" }
          ] }
        }
        """;

    private const string ErrorJson = """
        { "error": { "code": "invalid-coord", "info": "Invalid coordinate provided" } }
        """;

    [Fact]
    public async Task GetNearbyAsync_MapsFieldsAndSortsByDistance()
    {
        var client = CreateClient(GeoSearchJson, out _, preferredLanguage: "en");

        var places = await client.GetNearbyAsync(40.4168, -3.7038, 1000);

        Assert.Equal(2, places.Count);
        Assert.Equal(1, places[0].PageId);
        Assert.Equal("Sol (Madrid)", places[0].Title);
        Assert.Equal("en", places[0].Language);
        Assert.Equal(40.4169, places[0].Lat);
        Assert.Equal(-3.7035, places[0].Lon);
        Assert.Equal(25.1, places[0].DistanceMeters);
        Assert.Equal("Far Place", places[1].Title);
    }

    [Fact]
    public async Task GetNearbyAsync_SearchesEnglish_ThenUsesSpanishTitlesWhenTheArticleExists()
    {
        var client = CreateClient(
            uri => uri.Query.Contains("list=geosearch") ? GeoSearchJson : LangLinksJson, out var handler);

        var places = await client.GetNearbyAsync(40.4168, -3.7038, 1000);

        Assert.Equal(("Puerta del Sol", "es"), (places[0].Title, places[0].Language));
        Assert.Equal(("Far Place", "en"), (places[1].Title, places[1].Language));
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, uri => Assert.Equal("en.wikipedia.org", uri.Host));
        var langLinks = Uri.UnescapeDataString(handler.Requests[1].Query);
        Assert.Contains("prop=langlinks", langLinks);
        Assert.Contains("lllang=es", langLinks);
        Assert.Contains("lllimit=max", langLinks);
        Assert.Contains("pageids=1|2", langLinks);
    }

    [Fact]
    public async Task GetNearbyAsync_KeepsEnglishTitles_WhenTheSpanishTitlesFail()
    {
        var client = CreateClient(
            uri => uri.Query.Contains("list=geosearch") ? GeoSearchJson : "not json", out _);

        var places = await client.GetNearbyAsync(40.4168, -3.7038, 1000);

        Assert.Equal(("Sol (Madrid)", "en"), (places[0].Title, places[0].Language));
        Assert.All(places, place => Assert.False(place.TitleChecked));
    }

    [Fact]
    public async Task GetNearbyAsync_DoesNotWaitLong_ForSlowSpanishTitles()
    {
        var handler = new SlowLangLinksHandler();
        var client = new WikipediaClient(new HttpClient(handler),
            Options.Create(new WikipediaOptions { SearchLanguage = "en", PreferredLanguage = "es" }),
            NullLogger<WikipediaClient>.Instance);
        var started = DateTime.UtcNow;

        var places = await client.GetNearbyAsync(40.4168, -3.7038, 1000);

        Assert.InRange(DateTime.UtcNow - started, TimeSpan.Zero, WikipediaClient.TitlesTimeout + TimeSpan.FromSeconds(2));
        Assert.Equal(("Sol (Madrid)", false), (places[0].Title, places[0].TitleChecked));
    }

    [Fact]
    public async Task GetNearbyAsync_DoesNotSendTitleChecked_ToThePhone()
    {
        var client = CreateClient(GeoSearchJson, out _, preferredLanguage: "en");
        var places = await client.GetNearbyAsync(40.4168, -3.7038, 1000);

        var json = System.Text.Json.JsonSerializer.Serialize(places[0], System.Text.Json.JsonSerializerOptions.Web);

        Assert.DoesNotContain("titleChecked", json);
        Assert.Contains("\"language\":\"en\"", json);
    }

    [Fact]
    public async Task GetNearbyAsync_UsesDotsInCoordinates_EvenWithSpanishCulture()
    {
        var client = CreateClient(GeoSearchJson, out var handler, preferredLanguage: "en");
        var originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("es-ES");

        try
        {
            await client.GetNearbyAsync(40.4168, -3.7038, 500);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }

        var query = Uri.UnescapeDataString(handler.Requests[0].Query);
        Assert.Contains("gscoord=40.4168|-3.7038", query);
        Assert.Contains("gsradius=500", query);
    }

    [Fact]
    public async Task GetNearbyAsync_ThrowsWhenWikipediaReturnsError()
    {
        var client = CreateClient(ErrorJson, out _);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetNearbyAsync(0, 0, 1000));
    }

    [Fact]
    public async Task GetArticleAsync_ReadsTheArticleByTitle_InItsLanguage()
    {
        var client = CreateClient("""
            {
              "batchcomplete": true,
              "query": { "pages": [ {
                "pageid": 2554593, "ns": 0, "title": "Puerta del Sol",
                "extract": "  La Puerta del Sol es una plaza de Madrid.  ",
                "coordinates": [ { "lat": 40.4169, "lon": -3.7035, "primary": true, "globe": "earth" } ]
              } ] }
            }
            """, out var handler);

        var article = await client.GetArticleAsync("es", "Puerta del Sol");

        Assert.NotNull(article);
        Assert.Equal("es", article.Language);
        Assert.Equal("Puerta del Sol", article.Title);
        Assert.Equal("La Puerta del Sol es una plaza de Madrid.", article.Extract);
        Assert.Equal(40.4169, article.Lat);
        Assert.Equal(-3.7035, article.Lon);
        var request = handler.Requests.Single();
        Assert.Equal("es.wikipedia.org", request.Host);
        var query = Uri.UnescapeDataString(request.Query);
        Assert.Contains("titles=Puerta del Sol", query);
        Assert.Contains("redirects=1", query);
        Assert.Contains("prop=extracts|coordinates", query);
        Assert.Contains("explaintext=1", query);
    }

    [Fact]
    public async Task GetArticleAsync_EscapesTheTitle()
    {
        var client = CreateClient("""{ "query": { "pages": [] } }""", out var handler);

        await client.GetArticleAsync("en", "Rock & Roll Hall of Fame");

        Assert.Contains("titles=Rock%20%26%20Roll%20Hall%20of%20Fame", handler.Requests.Single().AbsoluteUri);
    }

    [Theory]
    [InlineData("""{ "query": { "pages": [ { "pageid": 0, "title": "Nope", "missing": true } ] } }""")]
    [InlineData("""{ "query": { "pages": [ { "pageid": 5, "title": "Empty", "extract": "" } ] } }""")]
    public async Task GetArticleAsync_ReturnsNull_ForMissingOrEmptyPages(string json)
    {
        var client = CreateClient(json, out _);

        Assert.Null(await client.GetArticleAsync("en", "Nope"));
    }

    [Fact]
    public async Task GetArticleAsync_ThrowsWhenWikipediaReturnsError()
    {
        var client = CreateClient(ErrorJson, out _);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetArticleAsync("en", "Anything"));
    }

    [Theory]
    [InlineData("es", "Puerta del Sol", "https://es.wikipedia.org/wiki/Puerta_del_Sol")]
    [InlineData("en", "AC/DC", "https://en.wikipedia.org/wiki/AC/DC")]
    [InlineData("es", "Museo Nacional Centro de Arte Reina Sofía",
        "https://es.wikipedia.org/wiki/Museo_Nacional_Centro_de_Arte_Reina_Sof%C3%ADa")]
    [InlineData("en", "Rock & Roll?", "https://en.wikipedia.org/wiki/Rock_%26_Roll%3F")]
    public void ArticleUrl_LinksToTheArticle(string language, string title, string expected)
    {
        Assert.Equal(expected, WikipediaOptions.ArticleUrl(language, title));
    }

    private static WikipediaClient CreateClient(string json, out StubHandler handler, string preferredLanguage = "es") =>
        CreateClient(_ => json, out handler, preferredLanguage);

    private static WikipediaClient CreateClient(
        Func<Uri, string> respond, out StubHandler handler, string preferredLanguage = "es")
    {
        handler = new StubHandler(respond);
        var options = Options.Create(new WikipediaOptions { SearchLanguage = "en", PreferredLanguage = preferredLanguage });
        return new WikipediaClient(new HttpClient(handler), options, NullLogger<WikipediaClient>.Instance);
    }

    // Geosearch answers at once; the langlinks request never does (until it is cancelled).
    private class SlowLangLinksHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!request.RequestUri!.Query.Contains("list=geosearch"))
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(GeoSearchJson, Encoding.UTF8, "application/json"),
            };
        }
    }

    private class StubHandler(Func<Uri, string> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(respond(request.RequestUri!), Encoding.UTF8, "application/json"),
            });
        }
    }
}
