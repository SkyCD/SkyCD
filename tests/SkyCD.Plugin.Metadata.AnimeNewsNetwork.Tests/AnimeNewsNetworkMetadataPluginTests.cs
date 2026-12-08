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
            Plugin().ResolveUrl(new OnlineMetadataRequest("Cowboy Bebop",
                "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1", "en")));
    }

    [Fact]
    public void EmptyRequestResolvesNothing()
    {
        Assert.Null(Plugin().ResolveUrl(new OnlineMetadataRequest("", null, "en")));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("ann-encyclopedia.html"));
        var plugin = new AnimeNewsNetworkMetadataPlugin(http);
        var request = new OnlineMetadataRequest("", "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1", "en");

        var result = await plugin.FetchAsync(request, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("ann", result.SourceId);
        Assert.Equal(request.Url, result.SourceUrl);
        Assert.Equal(request.Url, http.Requested.Single());
        Assert.Equal("Cowboy Bebop", result.Facts["Title"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.com/anime/1")]
    public async Task TitleMatchWithoutAProviderRecordUrl_SkipsLookup(string? url)
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("ann-search.html"));
        var plugin = new AnimeNewsNetworkMetadataPlugin(http);

        var result = await plugin.FetchAsync(new OnlineMetadataRequest("Cowboy Bebop", url, "en"),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(result.Facts);
        Assert.Empty(http.Requested);
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await new AnimeNewsNetworkMetadataPlugin(new StubMetadataHttpClient(_ => null!))
            .FetchAsync(new OnlineMetadataRequest(null, "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1", "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("HttpRequestException", result.Error);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("ann-encyclopedia.html"));
        var plugin = OnlineMetadataDiscovery.Discover<AnimeNewsNetworkMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = new OnlineMetadataRequest("", "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1", "en");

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
