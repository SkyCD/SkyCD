using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.GenDesc.Translation;
using SkyCD.Plugin.Feature.GoogleTranslation.Exceptions;
using SkyCD.SDK.Capabilities;

namespace SkyCD.Plugin.Feature.GoogleTranslation;

public sealed class GoogleTranslationPlugin : IPluginCapability, IGenDescTranslator
{
    private const string ApiKeyVariable = "SKYCD_GOOGLE_TRANSLATION_API_KEY";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly HttpClient client;
    private readonly Func<string?> getApiKey;

    public GoogleTranslationPlugin() : this(Client, () => Environment.GetEnvironmentVariable(ApiKeyVariable)) { }

    internal GoogleTranslationPlugin(HttpClient client, Func<string?> getApiKey)
    {
        this.client = client;
        this.getApiKey = getApiKey;
    }

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
        CancellationToken cancellationToken)
    {
        if (values.Count == 0)
        {
            return [];
        }

        var key = getApiKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new GoogleTranslationException($"configure {ApiKeyVariable}");
        }

        var translated = new List<string>(values.Count);
        foreach (var batch in values.Chunk(25))
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                "https://translation.googleapis.com/language/translate/v2");
            request.Headers.Add("x-goog-api-key", key);
            request.Content = JsonContent.Create(new { q = batch, target = language, format = "text" });
            try
            {
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var result = await response.Content.ReadFromJsonAsync<JsonDocument>(
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                var items = result!.RootElement.GetProperty("data").GetProperty("translations");
                if (items.GetArrayLength() != batch.Length)
                {
                    throw new GoogleTranslationException("the service returned an unexpected number of results");
                }

                foreach (var item in items.EnumerateArray())
                {
                    translated.Add(item.GetProperty("translatedText").GetString()
                        ?? throw new GoogleTranslationException("the service returned an empty result"));
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException or KeyNotFoundException ||
                                              exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new GoogleTranslationException("the service request did not complete successfully", exception);
            }
        }

        return translated;
    }
}
