using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.Metadata.Wikipedia.Parsing;
using Xunit;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Metadata.Wikipedia.Tests;

public class WikipediaMetadataPluginTests
{
    private static WikipediaMetadataPlugin Plugin(string body = "") =>
        new(new StubMetadataHttpClient(body));

    [Theory]
    [InlineData("Series.S02E03.mkv", null)]
    [InlineData("Series.mkv", "123")]
    public async Task CatalogLookupSkipsEpisodeTitleSearch(string fileName, string? seriesId)
    {
        var http = new StubMetadataHttpClient("");
        var target = MetadataTarget.Text("Series");
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["FileName"] = fileName;
        if (seriesId is not null) properties["SeriesImdbId"] = seriesId;

        var result = await new WikipediaMetadataPlugin(http).GatherAsync(target, properties, CancellationToken.None);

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
        var target = direct ? MetadataTarget.Url("https://en.wikipedia.org/wiki/Example_Film") : MetadataTarget.Text("Example Film");
        var properties = new Dictionary<string, string>();
        if (contentType is not null) properties["ContentType"] = contentType;

        var result = await new WikipediaMetadataPlugin(http).GatherAsync(target, properties, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Null(result.SourceUrl);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public void SummaryExtractsDescriptionAsGenre()
    {
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        WikipediaPageParser.ParseSummary(OnlineMetadataFixtures.Read("wikipedia-summary.json"), facts);

        Assert.Equal("Example Film", facts["Title"]);
        Assert.Equal("1999 film", facts["Genre"]);
        Assert.Contains("feature directed by Jane Doe", facts["Plot"]);
    }

    [Theory]
    [InlineData("https://de.wikipedia.org/wiki/Der_Himmel_%C3%BCber_Berlin", "de")]
    [InlineData("https://de.m.wikipedia.org/wiki/Der_Himmel_%C3%BCber_Berlin#Handlung", "de")]
    [InlineData("https://zh-min-nan.wikipedia.org/wiki/Der_Himmel_%C3%BCber_Berlin", "zh-min-nan")]
    [InlineData("https://www.wikipedia.org/wiki/Der_Himmel_%C3%BCber_Berlin", "en")]
    public void ResolvesSummaryFromArticleUrl(string article, string edition)
    {
        var url = Plugin().ResolveUrl(MetadataTarget.Url(article));

        Assert.Equal($"https://{edition}.wikipedia.org/api/rest_v1/page/summary/Der%20Himmel%20%C3%BCber%20Berlin", url);
    }

    [Fact]
    public void QueryUsesConfiguredLanguage()
    {
        var url = Plugin().ResolveUrl(MetadataTarget.Text("Example Film"),
            new Dictionary<string, string> { ["Language"] = "LT" });

        Assert.NotNull(url);
        Assert.StartsWith("https://lt.wikipedia.org/w/api.php", url);
        Assert.Contains("gapprefix=Example%20Film", url);
    }

    [Fact]
    public void EmptyRequestResolvesNothing()
    {
        Assert.Null(Plugin().ResolveUrl(MetadataTarget.Text("")));
    }

    [Fact]
    public async Task FetchReturnsFactsAndTheFetchedUrl()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("wikipedia-summary.json"));
        var plugin = new WikipediaMetadataPlugin(http);
        var request = MetadataTarget.Url("https://de.wikipedia.org/wiki/Example_Film");

        var result = await plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("wikipedia", result.SourceId);
        Assert.Equal(http.Requested.Single(), result.SourceUrl);
        Assert.Equal("https://de.wikipedia.org/api/rest_v1/page/summary/Example%20Film", result.SourceUrl);
        Assert.Equal("Example Film", result.Facts["Title"]);
    }

    [Theory]
    [InlineData("wikipedia-action.json", "Example Film", null)]
    [InlineData("wikipedia-action-missing.json", "Missing film", null)]
    [InlineData("wikipedia-action-disambiguation.json", "Example", null)]
    [InlineData("wikipedia-summary-disambiguation.json", null, "https://en.wikipedia.org/wiki/Example")]
    public async Task FetchMissingDisambiguationOrInsufficientArticlesReturnsFailure(string fixture, string? query, string? url)
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read(fixture));
        IMetadataGatherer plugin = new WikipediaMetadataPlugin(http);

        var result = await plugin.GatherAsync((url is null ? MetadataTarget.Text(query ?? string.Empty) : MetadataTarget.Url(url)), GenreProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(result.Facts);
        Assert.Equal(Assert.Single(http.Requested), result.SourceUrl);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public async Task FetchSelectsTheSameTitleWorkWithMatchingGenres()
    {
        var http = new StubMetadataHttpClient("""
            {"query":{"pages":{
                "1":{"title":"Example","pageprops":{"disambiguation":""},"extract":"Example is a horror film."},
                "2":{"title":"Example (1990 film)","extract":"Example is a 1990 romantic comedy film."},
                "3":{"title":"Example (1999 film)","extract":"Example is a 1999 supernatural horror film directed by Jane Doe.",
                     "thumbnail":{"source":"https://upload.wikimedia.org/wikipedia/en/example.png"}},
                "4":{"title":"Example Two","extract":"Example Two is a horror film."}
            }}}
            """);
        var result = await new WikipediaMetadataPlugin(http)
            .GatherAsync(MetadataTarget.Text("Example"), GenreProperties("Action|Horror"), CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Example (1999 film)", result.Facts["Title"]);
        Assert.Contains("directed by Jane Doe", result.Facts["Plot"]);
        Assert.EndsWith("/example.png", result.Facts["Image"]);
        Assert.EndsWith("/wiki/Example_%281999_film%29", result.SourceUrl);
        Assert.Single(http.Requested);
    }

    [Theory]
    [InlineData("Example is a romantic comedy film.", "Horror", null)]
    [InlineData("Example is a romantic drama film.", "Horror|Drama", null)]
    [InlineData("Example is a horror film festival.", "Horror", null)]
    [InlineData("Example is a horror novel adapted into a horror film.", "Horror", null)]
    [InlineData("Example is a film. Its protagonist enjoys horror novels.", "Horror", null)]
    [InlineData("Example is a horror television series.", "Horror", "Movie")]
    [InlineData("Example is a horror film.", "Horror", "Anime")]
    [InlineData("Example is a science-fiction television series.", "Sci-Fi", "TVSeries", true)]
    [InlineData("Example is a Japanese animated horror film.", "Horror", "Anime", true)]
    public async Task FetchRequiresGenreEvidenceAndCompatibleWorkType(string lead, string genre, string? type,
        bool succeeds = false)
    {
        var plugin = Plugin(System.Text.Json.JsonSerializer.Serialize(new
        {
            query = new { pages = new Dictionary<string, object> { ["1"] = new { title = "Example", extract = lead } } }
        }));
        var properties = GenreProperties(genre);
        if (type is not null) properties["Type"] = type;

        var result = await plugin.GatherAsync(MetadataTarget.Text("Example"), properties, CancellationToken.None);

        Assert.Equal(succeeds, result.Succeeded);
        if (!succeeds) Assert.Empty(result.Facts);
    }

    [Fact]
    public async Task FetchDefersWithoutRequestingWikipediaWhenCatalogGenresAreMissing()
    {
        var http = new StubMetadataHttpClient("");
        var result = await new WikipediaMetadataPlugin(http)
            .GatherAsync(MetadataTarget.Text("Example"), OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task FetchDefersWhenCandidatesMayBeIncomplete()
    {
        var plugin = Plugin("""
            {"continue":{"gapcontinue":"Example_(2001_film)"},"query":{"pages":{
                "1":{"title":"Example (1999 film)","extract":"Example is a 1999 horror film."}
            }}}
            """);
        var result = await plugin.GatherAsync(MetadataTarget.Text("Example"), GenreProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(result.Facts);
    }

    private static IDictionary<string, string> GenreProperties(string genre = "Horror")
    {
        var properties = OnlineMetadataTestRequest.VideoProperties();
        properties["Genre"] = genre;
        return properties;
    }

    [Fact]
    public async Task FetchRejectsPipeDelimitedTitlesWithoutRequestingWikipedia()
    {
        var http = new StubMetadataHttpClient("{}");
        var result = await new WikipediaMetadataPlugin(http)
            .GatherAsync(MetadataTarget.Text("The Matrix|Alien (film)"), OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("single Wikipedia article title", result.Error);
        Assert.Empty(http.Requested);
    }

    [Fact]
    public async Task FetchDefersWhenMoreThanOneCandidateQualifies()
    {
        var plugin = new WikipediaMetadataPlugin(new StubMetadataHttpClient("""
            {"query":{"pages":{"1":{"title":"Example (1999 film)","extract":"Example is a 1999 horror film."},
                               "2":{"title":"Example (2001 film)","extract":"Example is a 2001 horror film."}}}}
            """));
        var result = await plugin.GatherAsync(MetadataTarget.Text("Example"), GenreProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Empty(result.Facts);
    }

    [Fact]
    public async Task FetchWithoutALookupFailsWithoutFetching()
    {
        var http = new StubMetadataHttpClient("{}");
        var result = await new WikipediaMetadataPlugin(http)
            .GatherAsync(MetadataTarget.Text(string.Empty), OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Null(result.SourceUrl);
        Assert.Empty(http.Requested);
    }

    [Fact]
    public async Task FetchConvertsFetcherFailureIntoAResult()
    {
        var result = await new WikipediaMetadataPlugin(new StubMetadataHttpClient(_ => null!))
            .GatherAsync(MetadataTarget.Text("Example Film"), GenreProperties(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("HttpRequestException", result.Error);
    }

    [Fact]
    public async Task DiscoveredPluginFetchesThroughTheInjectedHttpClient()
    {
        var http = new StubMetadataHttpClient(OnlineMetadataFixtures.Read("wikipedia-summary.json"));
        var plugin = OnlineMetadataDiscovery.Discover<WikipediaMetadataPlugin>(http);
        using var cancellation = new CancellationTokenSource();
        var request = MetadataTarget.Url("https://de.wikipedia.org/wiki/Example_Film");

        var result = await plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), cancellation.Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Example Film", result.Facts["Title"]);
        var sent = Assert.Single(http.Requests);
        Assert.Equal("https://de.wikipedia.org/api/rest_v1/page/summary/Example%20Film", sent.Uri?.AbsoluteUri);
        Assert.Equal(System.Net.Http.HttpMethod.Get, sent.Method);
        Assert.Equal(TimeSpan.FromSeconds(1), sent.Interval);
        Assert.Equal(cancellation.Token, sent.Token);
    }

    [Fact]
    public void AssemblyIsDiscoveredAsAnOnlineMetadataSource()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(WikipediaMetadataPlugin).Assembly);

        Assert.Equal("skycd.metadata-wikipedia", plugin.Id);
        var capability = Assert.IsType<WikipediaMetadataPlugin>(
            Assert.Single(plugin.Capabilities.OfType<IMetadataGatherer>()));
        Assert.Equal("wikipedia", capability.SourceId);
        Assert.Contains("wikipedia.org", capability.KnownHosts);
    }
}
