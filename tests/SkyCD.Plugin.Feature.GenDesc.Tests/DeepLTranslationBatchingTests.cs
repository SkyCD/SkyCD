using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Translation;
using Xunit;

namespace SkyCD.Plugin.Feature.GenDesc.Tests;

public sealed class DeepLTranslationBatchingTests
{
    [Theory]
    [InlineData("deepl-free", 'a', 45000)]
    [InlineData("deepl-pro", 'é', 9000)]
    public async Task SplitsOversizedJsonBodiesAndPreservesTextOrder(string backend, char character, int length)
    {
        using var handler = new DeepLHandler();
        using var client = new HttpClient(handler);
        var plugin = CreatePlugin(client, backend);
        var values = Enumerable.Range(1, 3).Select(index => $"{index}:{new string(character, length)}").ToArray();

        var translated = await plugin.TranslateAsync(values, "de", CancellationToken.None);

        Assert.Equal(new[] { "translated:1", "translated:2", "translated:3" }, translated);
        Assert.Equal(new[] { 2, 1 }, handler.BatchCounts);
    }

    [Fact]
    public async Task OversizedIndividualValueIsRejectedWithoutSendingIt()
    {
        using var handler = new DeepLHandler();
        using var client = new HttpClient(handler);
        var plugin = CreatePlugin(client, "deepl-free");

        var exception = await Assert.ThrowsAnyAsync<System.InvalidOperationException>(
            () => plugin.TranslateAsync([new string('a', 128 * 1024)], "de", CancellationToken.None));

        Assert.Contains("individual value exceeds", exception.Message);
        Assert.Empty(handler.BatchCounts);
    }

    private static TranslationPlugin CreatePlugin(HttpClient client, string backend)
    {
        var plugin = new TranslationPlugin(client);
        plugin.ApplySettings(new Dictionary<string, string?> { ["backend"] = backend, [$"{backend}.apiKey"] = "test-key" });
        return plugin;
    }

    private sealed class DeepLHandler : HttpMessageHandler
    {
        public List<int> BatchCounts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var bytes = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length > 128 * 1024)
            {
                return new HttpResponseMessage(HttpStatusCode.RequestEntityTooLarge);
            }

            using var body = JsonDocument.Parse(bytes);
            Assert.Equal("DE", body.RootElement.GetProperty("target_lang").GetString());
            var texts = body.RootElement.GetProperty("text").EnumerateArray().ToArray();
            BatchCounts.Add(texts.Length);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    translations = texts.Select(value => new { text = $"translated:{value.GetString()![0]}" }).ToArray()
                })
            };
        }
    }
}
