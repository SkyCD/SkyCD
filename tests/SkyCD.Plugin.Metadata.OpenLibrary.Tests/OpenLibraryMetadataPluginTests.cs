using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Localization;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Metadata.OpenLibrary.Tests;

public sealed class OpenLibraryMetadataPluginTests
{
    [Theory]
    [InlineData("9780140328721", "9780140328721", 1, true)]
    [InlineData("9780140328721", "9780140328721", 2, false)]
    [InlineData("0140328726", "9780140328721", 1, true)]
    [InlineData("9780140328721", "0140328726", 1, true)]
    [InlineData("0-8044-2957-x", "9780804429573", 1, true)]
    [InlineData("0140328725", "9780140328721", 1, false)]
    [InlineData("0140328726", "9790140328720", 1, false)]
    [InlineData("9790140328720", "9790140328720", 1, true)]
    public async Task OpenLibraryAcceptsUniquelyIdentifiedBook(string queryIsbn, string listedIsbn, int hits,
        bool accepted)
    {
        var first = $$"""
            {"key":"/works/OL1W","title":"Fantastic Mr. Fox","author_name":["Roald Dahl"],"isbn":["{{listedIsbn}}"]}
            """;
        var second = first.Replace("/works/OL1W", "/works/OL2W", System.StringComparison.Ordinal);
        var rows = hits == 1 ? first : first + "," + second;
        var provider = new OpenLibraryMetadataPlugin(new StubFetcher($$"""{"numFound":{{hits}},"docs":[{{rows}}]}"""));

        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            $$"""{"Identifier":"{{queryIsbn}}"}""", null, "en"), CancellationToken.None);

        Assert.Equal(accepted, result.Succeeded);
        if (accepted)
        {
            Assert.Equal(13, result.Facts["ISBN"].Length);
        }
    }

    [Theory]
    [InlineData("Alice", """["Alice","Bob"]""", false)]
    [InlineData("Alice", """["Alice"]""", true)]
    [InlineData("Alice; Bob", """["Bob"," alice "]""", true)]
    [InlineData("Alice; Alice; Bob", """["Alice","Bob","Bob"]""", false)]
    public async Task OpenLibraryRequiresTheCompleteAuthorshipForTitleSearch(
        string taggedAuthors, string returnedAuthorsJson, bool accepted)
    {
        var provider = new OpenLibraryMetadataPlugin(new StubFetcher($$"""
            {"numFound":1,"docs":[{"key":"/works/OL2W","title":"Example","author_name":{{returnedAuthorsJson}}}]}
            """));
        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            $$"""{"Title":"Example","Creator":"{{taggedAuthors}}"}""", null, "en"), CancellationToken.None);

        Assert.Equal(accepted, result.Succeeded);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task OpenLibraryRequiresAnExactSearchHitCount(bool numFoundExact, bool accepted)
    {
        var provider = new OpenLibraryMetadataPlugin(new StubFetcher($$"""
            {"numFound":1,"numFoundExact":{{numFoundExact.ToString().ToLowerInvariant()}},"start":0,"docs":[
              {"key":"/works/OL1W","title":"Example","author_name":["Alice"]}
            ]}
            """));

        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            "{\"Title\":\"Example\",\"Creator\":\"Alice\"}", null, "en"), CancellationToken.None);

        Assert.Equal(accepted, result.Succeeded);
    }

    [Fact]
    public async Task SkipsWithoutScannerMetadataAndMakesNoRequest()
    {
        var fetcher = new StubFetcher("""{"numFound":0,"docs":[]}""");

        var result = await new OpenLibraryMetadataPlugin(fetcher).FetchAsync(
            new OnlineMetadataRequest("""{"Title":"A Comic"}""", null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(fetcher.Requested);
    }

    [Fact]
    public void IsDiscoveredAsAReplacementThatWaitsForBothBookScanners()
    {
        var assembly = typeof(OpenLibraryMetadataPlugin).Assembly;
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(assembly);

        Assert.Equal("skycd.metadata-openlibrary", plugin.Id);
        Assert.Equal(["SkyCD.Plugin.EBook", "SkyCD.Plugin.EComic"], plugin.RequiredPluginIds.Order());
        Assert.Equal(["skycd.metadata-media-lookup"], plugin.ReplacedPluginIds);
        Assert.Equal("50", Metadata(assembly, "SkyCD.Metadata.Priority"));
        Assert.False(plugin.ToDocument().IsEnabled);
        var capability = Assert.IsType<OpenLibraryMetadataPlugin>(
            Assert.Single(plugin.Capabilities.OfType<IOnlineMetadataSourceCapability>()));
        Assert.Equal("openlibrary", capability.SourceId);
        Assert.Contains("openlibrary.org", capability.KnownHosts);
    }

    [Fact]
    public void ExplainsItsMediaMetadataAndNetworkUseInBothLanguages()
    {
        var plugin = Assert.IsType<OpenLibraryMetadataPlugin>(
            new DiscoveredPluginFactory().BuildFromAssembly(typeof(OpenLibraryMetadataPlugin).Assembly)
                .Capabilities.OfType<IPluginConfigurationCapability>().Single());

        Assert.Equal(["openlibrary"], plugin.Configurations.Select(static page => page.ConfigurationId));
        Assert.Contains("ui.NetworkUse", plugin.GetTranslations()["en"]);
        Assert.Contains("ui.NetworkUse", plugin.GetTranslations()["lt"]);
        Assert.IsAssignableFrom<ILocalizationPluginCapability>(plugin);
    }

    private static string? Metadata(Assembly assembly, string key) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == key).Value;
}
