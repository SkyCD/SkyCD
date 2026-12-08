using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Runtime.Factories;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Metadata.AnimeNewsNetwork.Tests;

public class AnimeNewsNetworkMetadataPluginTests
{
    private static AnimeNewsNetworkMetadataPlugin Plugin(string body = "") => new(new StubMetadataHttpClient(body));

    [Theory]
    [InlineData("AnimeNewsNetworkId", "123")]
    [InlineData("ScannedAnimeNewsNetworkId", "123")]
    public async Task CatalogLookupFetchesStoredRecordDirectly(string key, string id)
    {
        var http = new StubMetadataHttpClient("""<html><head><meta property="og:title" content="Example"></head></html>""");
        var request = OnlineMetadataTestRequest.ForVideo("Example", null, "en");
        request.Properties["FileName"] = "Example.mkv";
        request.Properties[key] = id;

        var result = await new AnimeNewsNetworkMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("https://www.animenewsnetwork.com/encyclopedia/anime.php?id=123", Assert.Single(http.Requested));
    }

    [Fact]
    public async Task CatalogLookupSkipsTitleSearchWithoutConfirmedId()
    {
        var http = new StubMetadataHttpClient("");
        var request = OnlineMetadataTestRequest.ForVideo("Example", null, "en");
        request.Properties["FileName"] = "Example.mkv";

        var result = await new AnimeNewsNetworkMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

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
            direct ? "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1" : null, "en")
        {
            File = hasFile ? OnlineMetadataTestRequest.FileWithType(contentType) : null
        };

        var result = await new AnimeNewsNetworkMetadataPlugin(http).FetchAsync(request, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Null(result.SourceUrl);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public void ReadsProfileTable()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Plugin().Parse(OnlineMetadataFixtures.Read("ann-encyclopedia.html"), facts);

        Assert.Equal("Cowboy Bebop", facts["Title"]);
        Assert.Equal("TV", facts["Type"]);
        Assert.Equal("26", facts["Episodes"]);
        Assert.Equal("Sunrise", facts["Studio"]);
        Assert.Equal("Watanabe Shinichiro", facts["Director"]);
        Assert.DoesNotContain("Aoi Tada", facts["Episodes"]);
        Assert.DoesNotContain("Aoi Tada", facts["Studio"]);
        Assert.DoesNotContain("Aoi Tada", facts["Director"]);
        Assert.Contains("bounty hunters", facts["Plot"]);
    }

    [Fact]
    public void UsesAnExplicitEncyclopediaUrl()
    {
        Assert.Equal("https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1",
            Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("Cowboy Bebop",
                "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1", "en")));
    }

    [Fact]
    public void QueryFallsBackToTheSearchPage()
    {
        Assert.Equal("https://www.animenewsnetwork.com/encyclopedia/search/name?q=Cowboy%20Bebop",
            Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("Cowboy Bebop", null, "en")));
    }

    [Fact]
    public void EmptyRequestResolvesNothing()
    {
        Assert.Null(Plugin().ResolveUrl(OnlineMetadataTestRequest.ForVideo("", null, "en")));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("ann-encyclopedia.html"));
        var plugin = new AnimeNewsNetworkMetadataPlugin(http);
        var request = OnlineMetadataTestRequest.ForVideo("", "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1", "en");

        var result = await plugin.FetchAsync(request, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("ann", result.SourceId);
        Assert.Equal(request.Url, result.SourceUrl);
        Assert.Equal(request.Url, http.Requested.Single());
        Assert.Equal("Cowboy Bebop", result.Facts["Title"]);
    }

    [Theory]
    [InlineData("Cowboy Bebop", "Cowboy%20Bebop", "")]
    [InlineData("Cowboy Bebop", "Cowboy%20Bebop%20%28TV%29", " (TV)")]
    [InlineData("カウボーイビバップ", "%E3%82%AB%E3%82%A6%E3%83%9C%E3%83%BC%E3%82%A4%E3%83%93%E3%83%90%E3%83%83%E3%83%97%20%28TV%29", " (TV)")]
    public async Task TitleSearch_FetchesTheUniqueDetailPage(string title, string encodedQuery, string qualifier)
    {
        var searchUrl = "https://www.animenewsnetwork.com/encyclopedia/search/name?q=" + encodedQuery;
        const string detailUrl = "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=13";
        var http = new StubMetadataHttpClient(url => url switch
        {
            _ when url == searchUrl => $"""
                <a href="/encyclopedia/anime.php?id=99">Another series</a>
                <a href="/encyclopedia/anime.php?id=13"><b>{title}</b><i>{qualifier}</i></a>
                """,
            detailUrl => OnlineMetadataFixtures.Read("ann-encyclopedia.html"),
            _ => null
        });
        IOnlineMetadataSourceCapability plugin = new AnimeNewsNetworkMetadataPlugin(http);

        var result = await plugin.FetchAsync(OnlineMetadataTestRequest.ForVideo(title + qualifier, null, "en"),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(detailUrl, result.SourceUrl);
        Assert.Equal("Cowboy Bebop", result.Facts["Title"]);
        Assert.Equal([searchUrl, detailUrl], http.Requested);
    }

    [Theory]
    [InlineData("Cowboy Bebop", true)]
    [InlineData("Unmatched Title", false)]
    public async Task TitleSearch_FailsWithoutAUniqueExactMatch(string query, bool ambiguous)
    {
        var body = OnlineMetadataFixtures.Read("ann-search.html");
        if (ambiguous)
        {
            body = body.Replace("</body>", """
                <a href="/encyclopedia/anime.php?id=9999">Cowboy Bebop</a>
                </body>
                """);
        }
        var http = new StubMetadataHttpClient(body);
        var plugin = new AnimeNewsNetworkMetadataPlugin(http);

        var result = await plugin.FetchAsync(OnlineMetadataTestRequest.ForVideo(query, null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Single(http.Requested);
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await new AnimeNewsNetworkMetadataPlugin(new StubMetadataHttpClient(_ => null!))
            .FetchAsync(OnlineMetadataTestRequest.ForVideo("Cowboy Bebop", null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("HttpRequestException", result.Error);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("ann-encyclopedia.html"));
        var plugin = OnlineMetadataDiscovery.Discover<AnimeNewsNetworkMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = OnlineMetadataTestRequest.ForVideo("", "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1", "en");

        var result = await plugin.FetchAsync(request, cancellation.Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Cowboy Bebop", result.Facts["Title"]);
        var sent = Assert.Single(http.Requests);
        Assert.Equal("https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1", sent.Uri?.AbsoluteUri);
        Assert.Equal(System.Net.Http.HttpMethod.Get, sent.Method);
        Assert.Equal(TimeSpan.Zero, sent.Interval);
        Assert.Equal(cancellation.Token, sent.Token);
    }

    [Fact]
    public void AssemblyIsDiscoveredAsAnOnlineMetadataSource()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(AnimeNewsNetworkMetadataPlugin).Assembly);

        Assert.Equal("skycd.metadata-ann", plugin.Id);
        var capability = Assert.IsType<AnimeNewsNetworkMetadataPlugin>(
            Assert.Single(plugin.Capabilities.OfType<IOnlineMetadataSourceCapability>()));
        Assert.Equal("ann", capability.SourceId);
        Assert.Equal("Anime News Network", capability.DisplayName);
    }
}
