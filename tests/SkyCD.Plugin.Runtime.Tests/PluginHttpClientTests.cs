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
    [Fact]
    public async Task RequestsShareOriginPacingAndHonorCancellation()
    {
        using var handler = new StubHandler();
        using var client = new HttpClient(handler);
        IHttpClient http = new PluginHttpClient(client, TimeProvider.System);
        var url = new Uri("https://openlibrary.org/search.json");

        Assert.Equal("{}", await http.GetStringAsync(url, CancellationToken.None, TimeSpan.FromMinutes(1)));
        Assert.Contains("SkyCD/", handler.UserAgent);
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
        IHttpClient http = new PluginHttpClient(client, TimeProvider.System);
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
        IHttpClient http = new PluginHttpClient(client, TimeProvider.System);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            http.GetStringAsync(new Uri("file:///example"), CancellationToken.None));
        Assert.Equal(0, handler.RequestCount);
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
