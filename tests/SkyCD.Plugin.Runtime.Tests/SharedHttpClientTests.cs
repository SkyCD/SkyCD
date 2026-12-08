using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.AniDb;
using SkyCD.Plugin.Metadata.AnimeNewsNetwork;
using SkyCD.Plugin.Metadata.Imdb;
using SkyCD.Plugin.Metadata.Wikipedia;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Services;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class SharedHttpClientTests
{
    private static readonly Version HostVersion = new(3, 7, 42);

    [Fact]
    public async Task RequestsShareOriginPacingAndHonorCancellation()
    {
        using var handler = new StubHandler();
        using var client = new HttpClient(handler);
        IHttpClient http = new SharedHttpClient(client, TimeProvider.System, HostVersion, new TestNetworkAvailability());
        var url = new Uri("https://openlibrary.org/search.json");

        Assert.Equal("{}", await http.GetStringAsync(url, CancellationToken.None, TimeSpan.FromMinutes(1)));
        Assert.Equal("SkyCD/3.7.42 (+https://github.com/SkyCD/SkyCD)", handler.UserAgent);
        using var cancellation = new CancellationTokenSource();
        var pending = http.GetStringAsync(url, cancellation.Token);

        Assert.False(pending.IsCompleted);
        Assert.Equal("{}", await http.GetStringAsync(new Uri("https://example.org/"), CancellationToken.None));
        Assert.False(pending.IsCompleted);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task SendsCustomRequestsAndReturnsBinaryErrorResponses()
    {
        using var handler = new StubHandler { StatusCode = HttpStatusCode.BadRequest };
        using var client = new HttpClient(handler);
        IHttpClient http = new SharedHttpClient(client, TimeProvider.System, HostVersion, new TestNetworkAvailability());
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://example.org/api");
        request.Headers.UserAgent.ParseAdd("PluginTest/1.0");
        request.Content = new ByteArrayContent([0, 255]);

        using var response = await http.SendAsync(request, CancellationToken.None);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("PluginTest/1.0", handler.UserAgent);
        Assert.Equal(new byte[] { 0, 255 }, await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task RejectsNonHttpUrlsBeforeUsingTransport()
    {
        using var handler = new StubHandler();
        using var client = new HttpClient(handler);
        IHttpClient http = new SharedHttpClient(client, TimeProvider.System, HostVersion, new TestNetworkAvailability());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            http.GetStringAsync(new Uri("file:///example"), CancellationToken.None));
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task OfflineRequestsWaitAndResumeWhenOnline()
    {
        using var handler = new StubHandler();
        using var client = new HttpClient(handler);
        var network = new TestNetworkAvailability(false);
        IHttpClient http = new SharedHttpClient(client, TimeProvider.System, HostVersion, network);

        var pending = http.GetStringAsync(new Uri("https://example.org/"), CancellationToken.None);
        Assert.False(pending.IsCompleted);
        Assert.Equal(0, handler.RequestCount);

        network.SetOnline(true);

        Assert.Equal("{}", await pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task OfflineRequestsCanBeCanceledWithoutDispatch()
    {
        using var handler = new StubHandler();
        using var client = new HttpClient(handler);
        using var cancellation = new CancellationTokenSource();
        var network = new TestNetworkAvailability(false);
        IHttpClient http = new SharedHttpClient(client, TimeProvider.System, HostVersion, network);

        var pending = http.GetStringAsync(new Uri("https://example.org/"), cancellation.Token);
        Assert.False(pending.IsCompleted);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        network.SetOnline(true);
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData("anidb", "https://anidb.net/anime/1")]
    [InlineData("ann", "https://www.animenewsnetwork.com/encyclopedia/anime.php?id=1")]
    [InlineData("imdb", "https://www.imdb.com/title/tt1234567/")]
    [InlineData("wikipedia", "https://en.wikipedia.org/wiki/Example")]
    public async Task MetadataLookupsUseSharedTransport(string source, string url)
    {
        const string title = "Example";
        using var handler = new StubHandler
        {
            ResponseBody = source == "wikipedia"
                ? """{"title":"Example","extract":"A synopsis."}"""
                : """<html><head><meta property="og:title" content="Example"></head></html>"""
        };
        using var client = new HttpClient(handler);
        var network = new TestNetworkAvailability(false);
        var http = new SharedHttpClient(client, TimeProvider.System, HostVersion, network);
        IMetadataGatherer plugin = source switch
        {
            "anidb" => new AniDbMetadataPlugin(http),
            "ann" => new AnimeNewsNetworkMetadataPlugin(http),
            "imdb" => new ImdbMetadataPlugin(http),
            _ => new WikipediaMetadataPlugin(http)
        };
        var request = MetadataTarget.Url(url);
        using var cancellation = new CancellationTokenSource();

        var pending = plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), cancellation.Token);
        Assert.False(pending.IsCompleted);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, handler.RequestCount);

        network.SetOnline(true);
        var success = await plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);
        Assert.True(success.Succeeded, success.Error);
        Assert.Equal(title, success.Facts["Title"]);
        Assert.Equal($"SkyCD/{HostVersion} (+https://github.com/SkyCD/SkyCD)", handler.UserAgent);

        handler.StatusCode = HttpStatusCode.ServiceUnavailable;
        var failure = await plugin.GatherAsync(request, OnlineMetadataTestRequest.VideoProperties(), CancellationToken.None);
        Assert.False(failure.Succeeded);
        Assert.Contains("HttpRequestException", failure.Error);
        Assert.Contains("503", failure.Error);
        Assert.Equal(2, handler.RequestCount);
    }

    private sealed class TestNetworkAvailability(bool isOnline = true) : INetworkAvailability
    {
        public bool IsOnline { get; private set; } = isOnline;
        public event EventHandler? ChangedState;

        public void SetOnline(bool available)
        {
            IsOnline = available;
            ChangedState?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public string UserAgent { get; private set; } = "";
        public HttpMethod? Method { get; private set; }
        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;
        public string ResponseBody { get; init; } = "{}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            UserAgent = request.Headers.UserAgent.ToString();
            Method = request.Method;
            var content = request.Content is { } body
                ? new ByteArrayContent(await body.ReadAsByteArrayAsync(cancellationToken))
                : new StringContent(ResponseBody);
            return new HttpResponseMessage(StatusCode) { Content = content };
        }
    }
}
