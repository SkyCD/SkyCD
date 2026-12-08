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
        var target = MetadataTarget.Text("Example");
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["FileName"] = "Example.mkv";
        properties[key] = id;

        var result = await new AniDbMetadataPlugin(http).GatherAsync(target, properties, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("https://anidb.net/anime/123", Assert.Single(http.Requested));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task TitleLookupRequiresAnimeEvidence(bool? anime)
    {
        var http = new StubMetadataHttpClient("""<a href="/anime/1">Neon Genesis Evangelion</a>""");
        var plugin = new AniDbMetadataPlugin(http);
        var properties = new Dictionary<string, string>();
        if (anime.HasValue) properties["IsAnime"] = anime.Value.ToString();

        var results = await plugin.SuggestAsync("Neon Genesis Evangelion.mkv", properties, CancellationToken.None);

        if (anime == true)
        {
            Assert.True(Assert.Single(results).CanApplyAutomatically);
            Assert.Single(http.Requested);
        }
        else
        {
            Assert.Empty(results);
            Assert.Empty(http.Requested);
        }
    }

    [Fact]
    public async Task SearchReturnsDistinctProviderRecordsAndMarksExactTitles()
    {
        var plugin = Plugin(OnlineMetadataFixtures.Read("anidb-search.html"));

        var results = await plugin.SuggestAsync("Neon Genesis Evangelion.mkv",
            new Dictionary<string, string> { ["Genre"] = "Anime" }, CancellationToken.None);

        Assert.Collection(results,
            exact =>
            {
                Assert.Equal("1", exact.ProviderId);
                Assert.Equal("Neon Genesis Evangelion", exact.Title);
                Assert.True(exact.IsExactTitleMatch);
                Assert.False(exact.CanApplyAutomatically);
            },
            alternative =>
            {
                Assert.Equal("9999", alternative.ProviderId);
                Assert.False(alternative.IsExactTitleMatch);
            });
    }

    [Fact]
    public async Task CatalogLookupSkipsTitleSearchWithoutConfirmedId()
    {
        var http = new StubMetadataHttpClient("");
        var target = MetadataTarget.Text("Example");
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["FileName"] = "Example.mkv";

        var result = await new AniDbMetadataPlugin(http).GatherAsync(target, properties, CancellationToken.None);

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
        var target = direct ? MetadataTarget.Url("https://anidb.net/anime/1") : MetadataTarget.Text("Example Film");
        var properties = new Dictionary<string, string>();
        if (contentType is not null) properties["ContentType"] = contentType;

        var result = await new AniDbMetadataPlugin(http).GatherAsync(target, properties, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Null(result.SourceUrl);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public void StoredIdResolvesWithATitleTarget()
    {
        var request = MetadataTarget.Text("An ambiguous title");
        var properties = new Dictionary<string, string> { ["AniDbId"] = "1" };

        Assert.Equal("https://anidb.net/anime/1", Plugin().ResolveUrl(request, properties));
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
            Plugin().ResolveUrl(MetadataTarget.Url("https://anidb.net/anime/1")));
    }

    [Fact]
    public void AcceptsTheMirrorHost()
    {
        Assert.Equal("https://anidb.info/anime/1",
            Plugin().ResolveUrl(MetadataTarget.Url("https://anidb.info/anime/1")));
    }

    [Fact]
    public void EmptyRequestResolvesNothing()
    {
        Assert.Null(Plugin().ResolveUrl(MetadataTarget.Text("")));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("anidb-anime.html"));
        var plugin = new AniDbMetadataPlugin(http);
        var request = MetadataTarget.Url("https://anidb.net/anime/1");

        var result = await plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("anidb", result.SourceId);
        Assert.Equal(request.Value, result.SourceUrl);
        Assert.Equal(request.Value, http.Requested.Single());
        Assert.Equal("Neon Genesis Evangelion", result.Facts["Title"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.com/anime/1")]
    public async Task TitleMatchWithoutAProviderRecordUrl_SkipsLookup(string? url)
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("anidb-search.html"));
        var plugin = new AniDbMetadataPlugin(http);
        var target = url is null ? MetadataTarget.Text("Neon Genesis Evangelion") : MetadataTarget.Url(url);
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["Query"] = "Neon Genesis Evangelion";

        var result = await plugin.GatherAsync(target, properties, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(result.Facts);
        Assert.Empty(http.Requested);
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await new AniDbMetadataPlugin(new StubMetadataHttpClient(_ => null!))
            .GatherAsync(MetadataTarget.Url("https://anidb.net/anime/1"), OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("HttpRequestException", result.Error);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("anidb-anime.html"));
        var plugin = OnlineMetadataDiscovery.Discover<AniDbMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = MetadataTarget.Url("https://anidb.net/anime/1");

        var result = await plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), cancellation.Token);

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
            Assert.Single(plugin.Capabilities.OfType<IMetadataGatherer>()));
        Assert.Equal("anidb", capability.SourceId);
        Assert.Contains("anidb.net", capability.KnownHosts);
    }
}
