using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Runtime.Factories;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Metadata.Imdb.Tests;

public class ImdbMetadataPluginTests
{
    private static ImdbMetadataPlugin Plugin(string body = "") => new(new StubMetadataHttpClient(body));

    [Theory]
    [InlineData("ImdbId", "123")]
    [InlineData("ScannedImdbId", "123")]
    public async Task CatalogLookupFetchesStoredRecordDirectly(string key, string id)
    {
        var http = new StubMetadataHttpClient("""<html><head><meta property="og:title" content="Example"></head></html>""");
        var request = OnlineMetadataTestRequest.ForVideo("Example", null, "en");
        request.Properties["FileName"] = "Example.mkv";
        request.Properties[key] = id;

        var result = await new ImdbMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("https://www.imdb.com/title/tt0000123/", Assert.Single(http.Requested));
    }

    [Fact]
    public async Task CatalogLookupSkipsTitleSearchWithoutConfirmedId()
    {
        var http = new StubMetadataHttpClient("");
        var request = OnlineMetadataTestRequest.ForVideo("Example", null, "en");
        request.Properties["FileName"] = "Example.mkv";

        var result = await new ImdbMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData("application/pdf", true, true)]
    [InlineData("audio/mpeg", true, false)]
    [InlineData("video/*", true, false)]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    public async Task FetchSkipsIneligibleFilesBeforeMakingRequests(string? contentType, bool hasFile, bool direct)
    {
        var http = new StubMetadataHttpClient("");
        var request = new OnlineMetadataRequest(direct ? null : "Example Film",
            direct ? "https://www.imdb.com/title/tt0133093/" : null, "en")
        {
            File = hasFile ? OnlineMetadataTestRequest.FileWithType(contentType) : null
        };

        var result = await new ImdbMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Null(result.SourceUrl);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public void ReadsJsonLdFacts()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title.html"), facts);

        Assert.Equal("The Matrix", facts["Title"]);
        Assert.Equal("Action|Sci-Fi", facts["Genre"]);
        Assert.Equal("1999", facts["Year"]);
        Assert.Equal("2 h 11 min", facts["Runtime"]);
        Assert.Equal("Lana Wachowski|Lilly Wachowski", facts["Director"]);
        Assert.Contains("Keanu Reeves", facts["Cast"]);
        Assert.Equal("8.7/10", facts["Rating"]);
        Assert.Equal("Matrix", facts["OriginalTitle"]);
    }

    [Fact]
    public void MovieFactsTakePrecedenceOverEarlierWebPageFacts()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title-mixed-graph.html"), facts);

        Assert.Equal("Film Title", facts["Title"]);
        Assert.Equal("Film plot", facts["Plot"]);
        Assert.Equal("2024", facts["Year"]);
        Assert.Equal("Drama", facts["Genre"]);
    }

    [Fact]
    public void ParseNeverOverwritesAnExistingFact()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = "Existing"
        };

        Plugin().Parse(OnlineMetadataFixtures.Read("imdb-title.html"), facts);

        Assert.Equal("Existing", facts["Title"]);
    }

    [Fact]
    public void GarbageBodyProducesNoFacts()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Plugin().Parse("<<<not html>>>", facts);

        Assert.Empty(facts.Keys);
    }

    [Theory]
    [InlineData("https://imdb.com/title/tt0133093/")]
    [InlineData("https://WWW.IMDB.COM/title/tt0133093/")]
    public void UsesAnExplicitTitleUrl(string url)
    {
        Assert.Equal(url, Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("The Matrix", url, "en")));
    }

    [Fact]
    public void QueryFallsBackToTheSearchPage()
    {
        var url = Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("The Matrix", null, "en"));

        Assert.Equal("https://www.imdb.com/find/?q=The%20Matrix&s=tt", url);
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Example")]
    [InlineData("https://fakeimdb.com/title/tt0133093/")]
    [InlineData("https://imdb.com.example.org/title/tt0133093/")]
    [InlineData("ftp://www.imdb.com/title/tt0133093/")]
    public void UnsupportedUrlWithoutAQueryResolvesNothing(string url)
    {
        Assert.Null(Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("", url, "en")));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var plugin = new ImdbMetadataPlugin(http);
        var request = OnlineMetadataTestRequest.ForVideo("", "https://www.imdb.com/title/tt0133093/", "en");

        var result = await plugin.FetchAsync(request, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("imdb", result.SourceId);
        Assert.Equal(request.Url, result.SourceUrl);
        Assert.Equal(request.Url, http.Requested.Single());
        Assert.Equal("The Matrix", result.Facts["Title"]);
    }

    [Fact]
    public async Task FetchFailsWhenTheDetailPageProvidesNoFacts()
    {
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var plugin = Plugin("<html><body></body></html>");

        var result = await plugin.FetchAsync(OnlineMetadataTestRequest.ForVideo("", detailUrl, "en"),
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
        var http = new StubMetadataHttpClient(url => url switch
        {
            searchUrl => OnlineMetadataFixtures.Read("imdb-search.html"),
            detailUrl => OnlineMetadataFixtures.Read("imdb-title.html"),
            _ => null
        });
        IOnlineMetadataSourceCapability plugin = new ImdbMetadataPlugin(http);

        var result = await plugin.FetchAsync(OnlineMetadataTestRequest.ForVideo("The Matrix", null, "en"),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Equal("The Matrix", result.Facts["Title"]);
        Assert.Equal([searchUrl, detailUrl], http.Requested);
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
        var http = new StubMetadataHttpClient(body);
        var plugin = new ImdbMetadataPlugin(http);

        var result = await plugin.FetchAsync(OnlineMetadataTestRequest.ForVideo(query, null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Single(http.Requested);
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await new ImdbMetadataPlugin(new StubMetadataHttpClient(_ => null!))
            .FetchAsync(OnlineMetadataTestRequest.ForVideo("The Matrix", null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("HttpRequestException", result.Error);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var plugin = OnlineMetadataDiscovery.Discover<ImdbMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = OnlineMetadataTestRequest.ForVideo("", "https://www.imdb.com/title/tt0133093/", "en");

        var result = await plugin.FetchAsync(request, cancellation.Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("The Matrix", result.Facts["Title"]);
        var sent = Assert.Single(http.Requests);
        Assert.Equal("https://www.imdb.com/title/tt0133093/", sent.Uri?.AbsoluteUri);
        Assert.Equal(System.Net.Http.HttpMethod.Get, sent.Method);
        Assert.Equal(TimeSpan.Zero, sent.Interval);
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
