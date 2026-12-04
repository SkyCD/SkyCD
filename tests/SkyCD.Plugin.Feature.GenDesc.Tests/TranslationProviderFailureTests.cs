using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Translation;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public sealed class TranslationProviderFailureTests
{
    [Theory]
    [InlineData("google")]
    [InlineData("google-web")]
    [InlineData("azure")]
    [InlineData("deepl-free")]
    [InlineData("deepl-pro")]
    public async Task UnsupportedTargetLanguage_ExplainsTheProviderRejection(string backend)
    {
        using var client = CreateClient(new ResponseHandler(HttpStatusCode.BadRequest,
            "{\"error\":{\"message\":\"The target language zz-invalid is not supported.\"}}"));
        var plugin = CreatePlugin(client, backend);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => plugin.TranslateAsync(["Hello world"], "zz-invalid", CancellationToken.None));

        Assert.Contains("target language is not supported", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("google")]
    [InlineData("google-web")]
    [InlineData("azure")]
    [InlineData("deepl-free")]
    [InlineData("deepl-pro")]
    public async Task ProviderTimeout_HasAUsefulMessage(string backend)
    {
        using var client = CreateClient(new TimeoutHandler());
        var plugin = CreatePlugin(client, backend);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => plugin.TranslateAsync(["Hello world"], "de", CancellationToken.None));

        Assert.Contains("timed out", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("google")]
    [InlineData("google-web")]
    [InlineData("azure")]
    [InlineData("deepl-free")]
    [InlineData("deepl-pro")]
    public async Task CallerCancellation_ContinuesToPropagate(string backend)
    {
        using var client = CreateClient(new CallerCancellationHandler());
        var plugin = CreatePlugin(client, backend);
        using var cancellation = new CancellationTokenSource();
        var translation = plugin.TranslateAsync(["Hello world"], "de", cancellation.Token);

        cancellation.CancelAfter(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => translation);
    }

    private static TranslationPlugin CreatePlugin(HttpClient client, string backend)
    {
        var plugin = new TranslationPlugin(client);
        plugin.ApplySettings(new Dictionary<string, string?>
        {
            ["backend"] = backend,
            [$"{backend}.apiKey"] = "test-key"
        });
        return plugin;
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler);

    private sealed class ResponseHandler(HttpStatusCode statusCode, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }

    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new TaskCanceledException("Provider request timed out."));
    }

    private sealed class CallerCancellationHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("The request should be cancelled before it returns.");
        }
    }
}
