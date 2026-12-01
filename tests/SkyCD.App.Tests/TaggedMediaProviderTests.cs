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
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task OpenLibraryAcceptsUniquelyIdentifiedBook(int hits, bool accepted)
    {
        const string first = """
            {"key":"/works/OL1W","title":"Matilda","author_name":["Roald Dahl"],"isbn":["9780140328721"]}
            """;
        const string second = """
            {"key":"/works/OL2W","title":"Matilda","author_name":["Roald Dahl"],"isbn":["9780140328721"]}
            """;
        var rows = hits == 1 ? first : first + "," + second;
        var provider = new OpenLibraryMetadataPlugin(new StubFetcher($$"""{"numFound":{{hits}},"docs":[{{rows}}]}"""));

        var result = await provider.FetchAsync(new OnlineMetadataRequest(
            """{"Identifier":"9780140328721"}""", null, "en"), CancellationToken.None);

        Assert.Equal(accepted, result.Succeeded);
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
