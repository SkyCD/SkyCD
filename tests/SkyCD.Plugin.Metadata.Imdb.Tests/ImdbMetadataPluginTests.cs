using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.OnlineMetadata.Models;
using SkyCD.Plugin.Runtime.Factories;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Metadata.Imdb.Tests;

public class ImdbMetadataPluginTests
{
    private static ImdbMetadataPlugin Plugin(string body = "") => new(new StubFetcher(body));

    [Fact]
    public void ReadsJsonLdFacts()
    {
        var facts = new DescriptionFacts();
        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title.html"), facts);

        Assert.Equal("The Matrix", facts.Get("Title"));
        Assert.Equal("Action|Sci-Fi", facts.Get("Genre"));
        Assert.Equal("1999", facts.Get("Year"));
        Assert.Equal("2 h 11 min", facts.Get("Runtime"));
        Assert.Equal("Lana Wachowski|Lilly Wachowski", facts.Get("Director"));
        Assert.Contains("Keanu Reeves", facts.Get("Cast"));
        Assert.Equal("8.7/10", facts.Get("Rating"));
        Assert.Equal("Matrix", facts.Get("OriginalTitle"));
    }

    [Fact]
    public void MovieFactsTakePrecedenceOverEarlierWebPageFacts()
    {
        var facts = new DescriptionFacts();
        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title-mixed-graph.html"), facts);

        Assert.Equal("Film Title", facts.Get("Title"));
        Assert.Equal("Film plot", facts.Get("Plot"));
        Assert.Equal("2024", facts.Get("Year"));
        Assert.Equal("Drama", facts.Get("Genre"));
    }

    [Fact]
    public void ParseNeverOverwritesAnExistingFact()
    {
        var facts = new DescriptionFacts();
        facts.Force("Title", "Existing");

        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title.html"), facts);

        Assert.Equal("Existing", facts.Get("Title"));
    }

    [Fact]
    public void GarbageBodyProducesNoFacts()
    {
        var facts = new DescriptionFacts();
        Plugin().Parse("<<<not html>>>", facts);

        Assert.Empty(facts.Keys);
    }

    [Theory]
    [InlineData("https://imdb.com/title/tt0133093/")]
    [InlineData("https://WWW.IMDB.COM/title/tt0133093/")]
    public void UsesAnExplicitTitleUrl(string url)
    {
        Assert.Equal(url, Plugin().ResolveUrl(new OnlineMetadataRequest("The Matrix", url, "en")));
    }

    [Fact]
    public void QueryFallsBackToTheSearchPage()
    {
        var url = Plugin().ResolveUrl(new OnlineMetadataRequest("The Matrix", null, "en"));

        Assert.Equal("https://www.imdb.com/find/?q=The%20Matrix&s=tt", url);
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Example")]
    [InlineData("https://fakeimdb.com/title/tt0133093/")]
    [InlineData("https://imdb.com.example.org/title/tt0133093/")]
    [InlineData("ftp://www.imdb.com/title/tt0133093/")]
    public void UnsupportedUrlWithoutAQueryResolvesNothing(string url)
    {
        Assert.Null(Plugin().ResolveUrl(new OnlineMetadataRequest("", url, "en")));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var fetcher = new StubFetcher(OnlineMetadataFixtures.Read("imdb-title.html"));
        var plugin = new ImdbMetadataPlugin(fetcher);
        var request = new OnlineMetadataRequest("", "https://www.imdb.com/title/tt0133093/", "en");

        var result = await plugin.FetchAsync(request, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("imdb", result.SourceId);
        Assert.Equal(request.Url, result.SourceUrl);
        Assert.Equal(request.Url, fetcher.Requested.Single());
        Assert.Equal("The Matrix", result.Facts["Title"]);
    }

    [Fact]
    public async Task FetchFailsWhenTheDetailPageProvidesNoFacts()
    {
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var plugin = Plugin("<html><body></body></html>");

        var result = await plugin.FetchAsync(new OnlineMetadataRequest("", detailUrl, "en"),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Contains("did not provide metadata facts", result.Error);
    }

    [Fact]
    public async Task TitleSearch_FetchesTheUniqueDetailPage()
    {
        const string searchUrl = "https://www.imdb.com/find/?q=The%20Matrix&s=tt";
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var fetcher = new StubFetcher(url => url switch
        {
            searchUrl => OnlineMetadataFixtures.Read("imdb-search.html"),
            detailUrl => OnlineMetadataFixtures.Read("imdb-title.html"),
            _ => null
        });
        IOnlineMetadataSourceCapability plugin = new ImdbMetadataPlugin(fetcher);

        var result = await plugin.FetchAsync(new OnlineMetadataRequest("The Matrix", null, "en"),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Equal("The Matrix", result.Facts["Title"]);
        Assert.Equal([searchUrl, detailUrl], fetcher.Requested);
    }

    [Theory]
    [InlineData("The Matrix", true)]
    [InlineData("Unmatched Title", false)]
    public async Task TitleSearch_FailsWithoutAUniqueExactMatch(string query, bool ambiguous)
    {
        var body = OnlineMetadataFixtures.Read("imdb-search.html");
        if (ambiguous)
        {
            body = body.Replace("</body>", """
                <a href="/title/tt9999999/">The Matrix</a>
                </body>
                """);
        }
        var fetcher = new StubFetcher(body);
        var plugin = new ImdbMetadataPlugin(fetcher);

        var result = await plugin.FetchAsync(new OnlineMetadataRequest(query, null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Single(fetcher.Requested);
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await new ImdbMetadataPlugin(new StubFetcher(_ => null!))
            .FetchAsync(new OnlineMetadataRequest("The Matrix", null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("HttpRequestException", result.Error);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var plugin = OnlineMetadataDiscovery.Discover<ImdbMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = new OnlineMetadataRequest("", "https://www.imdb.com/title/tt0133093/", "en");

        var result = await plugin.FetchAsync(request, cancellation.Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("The Matrix", result.Facts["Title"]);
        var sent = Assert.Single(http.Requests);
        Assert.Equal("https://www.imdb.com/title/tt0133093/", sent.Uri?.AbsoluteUri);
        Assert.Equal(System.Net.Http.HttpMethod.Get, sent.Method);
        Assert.Equal("SkyCD/3.0 OnlineMetadata (+https://github.com/SkyCD/SkyCD)", sent.UserAgent);
        Assert.Equal(cancellation.Token, sent.Token);
    }

    [Fact]
    public void AssemblyIsDiscoveredAsAnOnlineMetadataSource()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(ImdbMetadataPlugin).Assembly);

        Assert.Equal("skycd.metadata-imdb", plugin.Id);
        var capability = Assert.IsType<ImdbMetadataPlugin>(
            Assert.Single(plugin.Capabilities.OfType<IOnlineMetadataSourceCapability>()));
        Assert.Equal("imdb", capability.SourceId);
        Assert.Contains("imdb.com", capability.KnownHosts);
    }
}
