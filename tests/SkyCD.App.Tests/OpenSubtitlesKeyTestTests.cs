using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;
using Xunit;

namespace SkyCD.App.Tests;

public sealed class OpenSubtitlesKeyTestTests
{
    [Fact]
    public async Task MissingKey_IsReportedWithoutSendingARequest()
    {
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("a request was sent"));
        using var client = new HttpClient(handler);

        var result = await OpenSubtitlesKeyTest.RunAsync("   ", CancellationToken.None, client);

        Assert.Equal(OpenSubtitlesSettingsText.TestMissingKey, result);
        Assert.Equal(0, handler.Sent);
    }

    [Fact]
    public async Task AcceptedKey_SendsTheTrimmedKeyAndReportsSuccess()
    {
        string? apiKey = null;
        var handler = new StubHandler((request, _) =>
        {
            apiKey = request.Headers.GetValues("Api-Key").Single();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var client = new HttpClient(handler);

        var result = await OpenSubtitlesKeyTest.RunAsync("  secret  ", CancellationToken.None, client);

        Assert.Equal(OpenSubtitlesSettingsText.TestSucceeded, result);
        Assert.Equal("secret", apiKey);
        Assert.Equal(1, handler.Sent);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, OpenSubtitlesSettingsText.TestRejected)]
    [InlineData(HttpStatusCode.Unauthorized, OpenSubtitlesSettingsText.TestRejected)]
    [InlineData(HttpStatusCode.Forbidden, OpenSubtitlesSettingsText.TestRejected)]
    [InlineData(HttpStatusCode.UnprocessableEntity, OpenSubtitlesSettingsText.TestRejected)]
    [InlineData(HttpStatusCode.TooManyRequests, OpenSubtitlesSettingsText.TestQuota)]
    [InlineData(HttpStatusCode.InternalServerError, OpenSubtitlesSettingsText.TestFailed)]
    [InlineData(HttpStatusCode.NotFound, OpenSubtitlesSettingsText.TestFailed)]
    public async Task ProviderStatus_IsReportedAsAnActionableResult(HttpStatusCode status, string expected)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)));
        using var client = new HttpClient(handler);

        var result = await OpenSubtitlesKeyTest.RunAsync("secret", CancellationToken.None, client);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task ProviderErrors_DoNotExposeTheApiKey()
    {
        const string key = "super-secret-key";
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent($"the key {key} was rejected")
        }));
        using var client = new HttpClient(handler);

        var result = await OpenSubtitlesKeyTest.RunAsync(key, CancellationToken.None, client);

        Assert.Equal(OpenSubtitlesSettingsText.TestRejected, result);
        Assert.DoesNotContain(key, result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OfflineStatus_IsReportedAsANetworkFailure()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("no route to host"));
        using var client = new HttpClient(handler);

        var result = await OpenSubtitlesKeyTest.RunAsync("secret", CancellationToken.None, client);

        Assert.Equal(OpenSubtitlesSettingsText.TestNetwork, result);
    }

    [Fact]
    public async Task RequestTimeout_IsReportedAsATimeout()
    {
        var handler = new StubHandler((_, _) => throw new TaskCanceledException("timed out"));
        using var client = new HttpClient(handler);

        var result = await OpenSubtitlesKeyTest.RunAsync("secret", CancellationToken.None, client);

        Assert.Equal(OpenSubtitlesSettingsText.TestTimeout, result);
    }

    [Fact]
    public async Task CallerCancellation_Propagates()
    {
        var handler = new StubHandler((_, cancellationToken) =>
            Task.FromCanceled<HttpResponseMessage>(cancellationToken));
        using var client = new HttpClient(handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => OpenSubtitlesKeyTest.RunAsync("secret", cancellation.Token, client));
    }

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        private int sent;

        public int Sent => Volatile.Read(ref sent);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref sent);
            return send(request, cancellationToken);
        }
    }
}
