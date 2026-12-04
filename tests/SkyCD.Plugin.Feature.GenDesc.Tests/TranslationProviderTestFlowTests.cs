using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Translation.Configuration;
using SkyCD.SDK.Capabilities.AiText;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public sealed class TranslationProviderTestFlowTests
{
    [Theory]
    [InlineData("google", "translation.googleapis.com", "x-goog-api-key", "entered-key",
        """{"data":{"translations":[{"translatedText":"Hallo Welt"}]}}""")]
    [InlineData("deepl-free", "api-free.deepl.com", "Authorization", "DeepL-Auth-Key entered-key",
        """{"translations":[{"text":"Hallo Welt"}]}""")]
    [InlineData("deepl-pro", "api.deepl.com", "Authorization", "DeepL-Auth-Key entered-key",
        """{"translations":[{"text":"Hallo Welt"}]}""")]
    [InlineData("azure", "api.cognitive.microsofttranslator.com", "Ocp-Apim-Subscription-Key", "entered-key",
        """[{"translations":[{"text":"Hallo Welt"}]}]""")]
    public async Task TestSendsOneSampleWithEnteredConfiguration(string provider, string host,
        string keyHeader, string expectedKey, string response)
    {
        using var handler = new StubHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(host, request.RequestUri!.Host);
            Assert.Equal(expectedKey, Assert.Single(request.Headers.GetValues(keyHeader)));
            if (provider == "azure")
                Assert.Equal("westeurope", Assert.Single(request.Headers.GetValues("Ocp-Apim-Subscription-Region")));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) });
        });
        using var client = new HttpClient(handler);
        var settings = Settings(provider, " entered-key ");
        settings["azure.region"] = " westeurope ";

        Assert.Equal(TranslationSettingsText.TestSucceeded,
            await TranslationProviderTest.RunAsync(settings, null, CancellationToken.None, client));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task KeylessWebProviderTestSendsOneUnauthenticatedSample()
    {
        using var handler = new StubHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("translate.googleapis.com", request.RequestUri!.Host);
            Assert.Equal("/translate_a/single", request.RequestUri.AbsolutePath);
            Assert.Contains("tl=de", request.RequestUri.Query);
            Assert.Contains("q=Hello", request.RequestUri.Query);
            Assert.False(request.Headers.Contains("x-goog-api-key"));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[[["Hallo Welt","Hello world"]]]""")
            });
        });
        using var client = new HttpClient(handler);

        Assert.Equal(TranslationSettingsText.TestSucceeded,
            await TranslationProviderTest.RunAsync(new Dictionary<string, string?> { ["backend"] = "google-web" },
                null, CancellationToken.None, client));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task MissingKeySkipsTheRequest()
    {
        using var handler = new StubHandler((_, _) => throw new InvalidOperationException());
        using var client = new HttpClient(handler);

        Assert.Equal(TranslationSettingsText.TestMissingKey,
            await TranslationProviderTest.RunAsync(Settings("google", " "), null, CancellationToken.None, client));
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, TranslationSettingsText.TestRejected)]
    [InlineData(HttpStatusCode.BadRequest, TranslationSettingsText.TestRejected)]
    [InlineData(HttpStatusCode.TooManyRequests, TranslationSettingsText.TestQuota)]
    [InlineData((HttpStatusCode)456, TranslationSettingsText.TestQuota)]
    [InlineData(HttpStatusCode.ServiceUnavailable, TranslationSettingsText.TestFailed)]
    public async Task ProviderErrorsReturnSafeFeedback(HttpStatusCode status, string expected)
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("entered-key") })));

        Assert.Equal(expected,
            await TranslationProviderTest.RunAsync(Settings("google"), null, CancellationToken.None, client));
    }

    [Theory]
    [InlineData(false, TranslationSettingsText.TestNetwork)]
    [InlineData(true, TranslationSettingsText.TestTimeout)]
    public async Task ConnectionFailuresReturnSafeFeedback(bool timedOut, string expected)
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(timedOut
                ? new TaskCanceledException("entered-key")
                : new HttpRequestException("entered-key"))));

        Assert.Equal(expected,
            await TranslationProviderTest.RunAsync(Settings("google"), null, CancellationToken.None, client));
    }

    [Fact]
    public async Task ClosingThePageCanCancelAnInFlightTest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        using var client = new HttpClient(new StubHandler(async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException();
        }));

        var test = TranslationProviderTest.RunAsync(Settings("google"), null, cancellation.Token, client);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(test.IsCompleted);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test);
    }

    [Fact]
    public async Task AiTargetsCanBeTestedWithoutATranslationApiKey()
    {
        var ai = new RecordingAi();
        var settings = Settings("ai:plugin/model", null);

        Assert.Equal(TranslationSettingsText.TestUnavailable,
            await TranslationProviderTest.RunAsync(settings, null, CancellationToken.None));
        Assert.Equal(TranslationSettingsText.TestSucceeded,
            await TranslationProviderTest.RunAsync(settings, ai, CancellationToken.None));
        Assert.Equal("plugin/model", ai.Request?.TargetId);
        Assert.Equal("Hello world", ai.Request?.Input);
    }


    private static Dictionary<string, string?> Settings(string provider, string? key = "entered-key") =>
        new() { ["backend"] = provider, [$"{provider}.apiKey"] = key };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return send(request, cancellationToken);
        }
    }

    private sealed class RecordingAi : IAiTextGenerationApi
    {
        public AiTextRequest? Request { get; private set; }

        public IReadOnlyList<AiTextTarget> GetTargets() => [new("plugin/model", "Test model", "Local")];

        public Task<string> GenerateTextAsync(AiTextRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult("Hallo Welt");
        }
    }
}
