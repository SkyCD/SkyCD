using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.SDK.Capabilities.Networking;
using Xunit;

namespace SkyCD.Plugin.Runtime.Tests;

public sealed class PluginHttpClientTests
{
    private static readonly Version HostVersion = new(3, 7, 42);

    [Fact]
    public async Task RequestsShareOriginPacingAndHonorCancellation()
    {
        using var handler = new StubHandler();
        using var client = new HttpClient(handler);
        IHttpClient http = new PluginHttpClient(client, TimeProvider.System, HostVersion, static () => true);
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
        IHttpClient http = new PluginHttpClient(client, TimeProvider.System, HostVersion, static () => true);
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
        IHttpClient http = new PluginHttpClient(client, TimeProvider.System, HostVersion, static () => true);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            http.GetStringAsync(new Uri("file:///example"), CancellationToken.None));
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task OfflineRequestsFailWithoutUsingTransportAndRecoverWhenOnline()
    {
        using var handler = new StubHandler();
        using var client = new HttpClient(handler);
        var isOnline = false;
        IHttpClient http = new PluginHttpClient(client, TimeProvider.System, HostVersion, () => isOnline);
        var url = new Uri("https://example.org/");

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync(url, CancellationToken.None));
        Assert.Equal(HttpRequestError.ConnectionError, error.HttpRequestError);
        Assert.Equal(0, handler.RequestCount);

        isOnline = true;
        Assert.Equal("{}", await http.GetStringAsync(url, CancellationToken.None));
        Assert.Equal(1, handler.RequestCount);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public string UserAgent { get; private set; } = "";
        public HttpMethod? Method { get; private set; }
        public HttpStatusCode StatusCode { get; init; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            UserAgent = request.Headers.UserAgent.ToString();
            Method = request.Method;
            var content = request.Content is { } body
                ? new ByteArrayContent(await body.ReadAsByteArrayAsync(cancellationToken))
                : new StringContent("{}");
            return new HttpResponseMessage(StatusCode) { Content = content };
        }
    }
}
