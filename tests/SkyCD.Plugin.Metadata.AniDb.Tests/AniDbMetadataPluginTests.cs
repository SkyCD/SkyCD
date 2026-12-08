using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Runtime.Factories;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Metadata.AniDb.Tests;

public class AniDbMetadataPluginTests
{
    private static AniDbMetadataPlugin Plugin(string body = "") => new(new StubMetadataHttpClient(body));

    [Theory]
    [InlineData("AniDbId", "123")]
    [InlineData("ScannedAniDbId", "123")]
    public async Task CatalogLookupFetchesStoredRecordDirectly(string key, string id)
    {
        var http = new StubMetadataHttpClient("""<html><head><meta property="og:title" content="Example"></head></html>""");
        var request = OnlineMetadataTestRequest.ForVideo("Example", null, "en");
        request.Properties["FileName"] = "Example.mkv";
        request.Properties[key] = id;

        var result = await new AniDbMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("https://anidb.net/anime/123", Assert.Single(http.Requested));
    }

    [Fact]
    public async Task CatalogLookupSkipsTitleSearchWithoutConfirmedId()
    {
        var http = new StubMetadataHttpClient("");
        var request = OnlineMetadataTestRequest.ForVideo("Example", null, "en");
        request.Properties["FileName"] = "Example.mkv";

        var result = await new AniDbMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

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
            direct ? "https://anidb.net/anime/1" : null, "en")
        {
            File = hasFile ? OnlineMetadataTestRequest.FileWithType(contentType) : null
        };

        var result = await new AniDbMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Null(result.SourceUrl);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public void ReadsInfoboxDefinitionList()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Plugin().Parse(OnlineMetadataFixtures.Read("anidb-anime.html"), facts);

        Assert.Equal("Neon Genesis Evangelion", facts["Title"]);
        Assert.Equal("TV", facts["Type"]);
        Assert.Equal("26", facts["Episodes"]);
        Assert.Equal("24 min per ep", facts["Runtime"]);
        Assert.Equal("Anno Hideaki", facts["Director"]);
        Assert.Equal("Gainax", facts["Studio"]);
        Assert.Contains("giant cyborgs", facts["Plot"]);
    }

    [Fact]
    public void UsesAnExplicitAnimeUrl()
    {
        Assert.Equal("https://anidb.net/anime/1",
            Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("Evangelion", "https://anidb.net/anime/1", "en")));
    }

    [Fact]
    public void AcceptsTheMirrorHost()
    {
        Assert.Equal("https://anidb.info/anime/1",
            Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("", "https://anidb.info/anime/1", "en")));
    }

    [Fact]
    public void QueryFallsBackToTheSearchPage()
    {
        Assert.Equal("https://anidb.net/search/?q=Neon%20Genesis%20Evangelion",
            Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("Neon Genesis Evangelion", null, "en")));
    }

    [Fact]
    public void EmptyRequestResolvesNothing()
    {
        Assert.Null(Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("", null, "en")));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("anidb-anime.html"));
        var plugin = new AniDbMetadataPlugin(http);
        var request = OnlineMetadataTestRequest.ForVideo("", "https://anidb.net/anime/1", "en");

        var result = await plugin.FetchAsync(request, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("anidb", result.SourceId);
        Assert.Equal(request.Url, result.SourceUrl);
        Assert.Equal(request.Url, http.Requested.Single());
        Assert.Equal("Neon Genesis Evangelion", result.Facts["Title"]);
    }

    [Fact]
    public async Task TitleSearch_FetchesTheUniqueDetailPage()
    {
        const string searchUrl = "https://anidb.net/search/?q=Neon%20Genesis%20Evangelion";
        const string detailUrl = "https://anidb.net/anime/1";
        var http = new StubMetadataHttpClient(url => url switch
        {
            searchUrl => OnlineMetadataFixtures.Read("anidb-search.html"),
            detailUrl => OnlineMetadataFixtures.Read("anidb-anime.html"),
            _ => null
        });
        IOnlineMetadataSourceCapability plugin = new AniDbMetadataPlugin(http);

        var result = await plugin.FetchAsync(OnlineMetadataTestRequest.ForVideo("Neon Genesis Evangelion", null, "en"),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Equal("Neon Genesis Evangelion", result.Facts["Title"]);
        Assert.Equal([searchUrl, detailUrl], http.Requested);
    }

    [Theory]
    [InlineData("Neon Genesis Evangelion", true)]
    [InlineData("Unmatched Title", false)]
    public async Task TitleSearch_FailsWithoutAUniqueExactMatch(string query, bool ambiguous)
    {
        var body = OnlineMetadataFixtures.Read("anidb-search.html");
        if (ambiguous)
        {
            body = body.Replace("</body>", """
                <a href="/anime/9999">Neon Genesis Evangelion</a>
                </body>
                """);
        }
        var http = new StubMetadataHttpClient(body);
        var plugin = new AniDbMetadataPlugin(http);

        var result = await plugin.FetchAsync(OnlineMetadataTestRequest.ForVideo(query, null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Single(http.Requested);
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await new AniDbMetadataPlugin(new StubMetadataHttpClient(_ => null!))
            .FetchAsync(OnlineMetadataTestRequest.ForVideo("Evangelion", null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("HttpRequestException", result.Error);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("anidb-anime.html"));
        var plugin = OnlineMetadataDiscovery.Discover<AniDbMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = OnlineMetadataTestRequest.ForVideo("", "https://anidb.net/anime/1", "en");

        var result = await plugin.FetchAsync(request, cancellation.Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Neon Genesis Evangelion", result.Facts["Title"]);
        var sent = Assert.Single(http.Requests);
        Assert.Equal("https://anidb.net/anime/1", sent.Uri?.AbsoluteUri);
        Assert.Equal(System.Net.Http.HttpMethod.Get, sent.Method);
        Assert.Equal(TimeSpan.Zero, sent.Interval);
        Assert.Equal(cancellation.Token, sent.Token);
    }

    [Fact]
    public void AssemblyIsDiscoveredAsAnOnlineMetadataSource()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(AniDbMetadataPlugin).Assembly);

        Assert.Equal("skycd.metadata-anidb", plugin.Id);
        var capability = Assert.IsType<AniDbMetadataPlugin>(
            Assert.Single(plugin.Capabilities.OfType<IOnlineMetadataSourceCapability>()));
        Assert.Equal("anidb", capability.SourceId);
        Assert.Contains("anidb.net", capability.KnownHosts);
    }
}
