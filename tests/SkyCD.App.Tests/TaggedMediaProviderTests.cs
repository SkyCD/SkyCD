using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.MediaLookup;
using SkyCD.Plugin.OnlineMetadata.Sources;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class TaggedMediaProviderTests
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
    public async Task MusicBrainzUsesTheNestedArtistNameWhenTheCreditHasNoName()
    {
        var provider = new MusicBrainzMetadataPlugin(new StubFetcher("""
            {"count":1,"recordings":[
              {"id":"0ce981c5-d332-43d9-91d5-9e3d6d1c9411","title":"Song","artist-credit":[{"artist":{"name":"Artist"}}]}
            ]}
            """));

        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            """{"Title":"Song","Creator":"Artist"}""", null, "en"), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("Artist", result.Facts["Artist"]);
    }

    [Fact]
    public async Task MusicBrainzRejectsTwoExactRecordings()
    {
        var provider = new MusicBrainzMetadataPlugin(new StubFetcher("""
            {"count":2,"recordings":[
              {"id":"0ce981c5-d332-43d9-91d5-9e3d6d1c9411","title":"Song","artist-credit":[{"name":"Artist"}]},
              {"id":"0ce981c5-d332-43d9-91d5-9e3d6d1c9422","title":"Song","artist-credit":[{"name":"Artist"}]}
            ]}
            """));

        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            """{"Title":"Song","Creator":"Artist"}""", null, "en"), CancellationToken.None);

        Assert.False(result.Succeeded);
    }

    private sealed class StubFetcher(string response) : IWebFetcher
    {
        public Task<string> GetStringAsync(string url, CancellationToken cancellationToken) => Task.FromResult(response);
    }
}
