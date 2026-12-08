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
        var target = MetadataTarget.Text("Example");
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["FileName"] = "Example.mkv";
        properties[key] = id;

        var result = await new ImdbMetadataPlugin(http).GatherAsync(target, properties, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("https://www.imdb.com/title/tt0000123/", Assert.Single(http.Requested));
    }

    [Fact]
    public async Task SuggestUsesScannedIdentityWithoutSearchingByTitle()
    {
        var http = new StubMetadataHttpClient("");
        var plugin = new ImdbMetadataPlugin(http);
        var request = new OnlineMetadataSuggestionRequest("unidentified.mkv",
            new Dictionary<string, string> { ["ScannedImdbId"] = "tt0084787" });

        var result = Assert.Single(await plugin.SuggestAsync(request, CancellationToken.None));

        Assert.Equal("0084787", result.ProviderId);
        Assert.False(result.IsExactTitleMatch);
        Assert.Empty(http.Requested);
    }

    [Fact]
    public async Task SearchKeepsSameTitleRecordsSeparate()
    {
        var http = new StubMetadataHttpClient("""
            <li class="ipc-metadata-list-summary-item"><a href="/title/tt0084787/">The Thing</a> 1982</li>
            <li class="ipc-metadata-list-summary-item"><a href="/title/tt0905372/">The Thing</a> 2011</li>
            """);
        var plugin = new ImdbMetadataPlugin(http);

        var results = await plugin.SuggestAsync(new("The Thing.mkv", new Dictionary<string, string> { ["Year"] = "1982", ["Type"] = "Movie" }), CancellationToken.None);

        Assert.Equal(["0084787", "0905372"], results.Select(candidate => candidate.ProviderId));
        Assert.All(results, candidate => Assert.True(candidate.IsExactTitleMatch));
        Assert.Contains("1982", results[0].Details);
        Assert.Contains("2011", results[1].Details);
        Assert.Single(http.Requested);
    }

    [Fact]
    public async Task CatalogLookupSkipsTitleSearchWithoutConfirmedId()
    {
        var http = new StubMetadataHttpClient("");
        var target = MetadataTarget.Text("Example");
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["FileName"] = "Example.mkv";

        var result = await new ImdbMetadataPlugin(http).GatherAsync(target, properties, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData("application/pdf", true)]
    [InlineData("audio/mpeg", false)]
    [InlineData("video/*", false)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public async Task GatherSkipsIneligibleFilesBeforeMakingRequests(string? contentType, bool direct)
    {
        var http = new StubMetadataHttpClient("");
        var target = direct ? MetadataTarget.Url("https://www.imdb.com/title/tt0133093/") : MetadataTarget.Text("Example Film");
        var properties = new Dictionary<string, string>();
        if (contentType is not null) properties["ContentType"] = contentType;

        var result = await new ImdbMetadataPlugin(http).GatherAsync(target, properties, CancellationToken.None);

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
        Assert.Equal(url, Plugin().ResolveUrl(MetadataTarget.Url(url)));
    }

    [Theory]
    [InlineData("tt0133093")]
    [InlineData("0133093")]
    [InlineData("133093")]
    public async Task StoredIdWithTitleFetchesOnlyTheExactDetailPage(string id)
    {
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var request = MetadataTarget.Text("The Matrix");
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["ImdbId"] = id;

        var result = await new ImdbMetadataPlugin(http).GatherAsync(request, properties, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Equal(detailUrl, Assert.Single(http.Requested));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("tt")]
    [InlineData("tt0000000")]
    [InlineData("tt0133093/other")]
    public void AbsentOrMalformedStoredIdFallsBackToTheSearchPage(string? id)
    {
        var request = MetadataTarget.Text("The Matrix");
        var properties = id is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["ImdbId"] = id };

        Assert.Equal("https://www.imdb.com/find/?q=The%20Matrix&s=tt", Plugin().ResolveUrl(request, properties));
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Example")]
    [InlineData("https://fakeimdb.com/title/tt0133093/")]
    [InlineData("https://imdb.com.example.org/title/tt0133093/")]
    [InlineData("ftp://www.imdb.com/title/tt0133093/")]
    public void UnsupportedUrlWithoutAQueryResolvesNothing(string url)
    {
        Assert.Null(Plugin().ResolveUrl(MetadataTarget.Url(url)));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var plugin = new ImdbMetadataPlugin(http);
        var request = MetadataTarget.Url("https://www.imdb.com/title/tt0133093/");

        var result = await plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("imdb", result.SourceId);
        Assert.Equal(request.Value, result.SourceUrl);
        Assert.Equal(request.Value, http.Requested.Single());
        Assert.Equal("The Matrix", result.Facts["Title"]);
    }

    [Fact]
    public async Task FetchFailsWhenTheDetailPageProvidesNoFacts()
    {
        const string detailUrl = "https://www.imdb.com/title/tt0133093/";
        var plugin = Plugin("<html><body></body></html>");

        var result = await plugin.GatherAsync(MetadataTarget.Url(detailUrl),
            OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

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
        IMetadataGatherer plugin = new ImdbMetadataPlugin(http);

        var result = await plugin.GatherAsync(MetadataTarget.Text("The Matrix"),
            OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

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

        var result = await plugin.GatherAsync(MetadataTarget.Text(query), OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Single(http.Requested);
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await new ImdbMetadataPlugin(new StubMetadataHttpClient(_ => null!))
            .GatherAsync(MetadataTarget.Text("The Matrix"), OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("HttpRequestException", result.Error);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("imdb-title.html"));
        var plugin = OnlineMetadataDiscovery.Discover<ImdbMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = MetadataTarget.Url("https://www.imdb.com/title/tt0133093/");

        var result = await plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), cancellation.Token);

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
            Assert.Single(plugin.Capabilities.OfType<IMetadataGatherer>()));
        Assert.Equal("imdb", capability.SourceId);
        Assert.Contains("imdb.com", capability.KnownHosts);
    }
}
