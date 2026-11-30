using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.GenDesc.Translation;
using SkyCD.Plugin.Feature.Translation.Configuration;
using SkyCD.Plugin.Feature.Translation.Exceptions;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.AiText;

namespace SkyCD.Plugin.Feature.Translation;

public sealed class TranslationPlugin : IPluginSettingsConsumer, IGenDescTranslator, IAiTextGenerationConsumer
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly HttpClient client;
    private readonly Func<string, string?> getEnvironmentVariable;
    private volatile TranslationBackend backend = TranslationBackend.All[0];
    private IAiTextGenerationApi? aiText;

    public void InitializeAiTextGeneration(IAiTextGenerationApi api) => aiText = api;

    public TranslationPlugin() : this(Client, Environment.GetEnvironmentVariable) { }

    internal TranslationPlugin(HttpClient client, Func<string, string?> getEnvironmentVariable)
    {
        this.client = client;
        this.getEnvironmentVariable = getEnvironmentVariable;
    }

    public void ApplySettings(IReadOnlyDictionary<string, string?> settings) =>
        backend = TranslationBackend.FromSettings(settings);

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> values, string language,
        CancellationToken cancellationToken)
    {
        if (values.Count == 0)
        {
            return [];
        }

        var selected = backend;
        if (selected.Id.StartsWith(TranslationBackend.AiPrefix, StringComparison.Ordinal))
        {
            return await TranslateWithAiAsync(selected.Id[TranslationBackend.AiPrefix.Length..], values, language,
                cancellationToken).ConfigureAwait(false);
        }

        var key = getEnvironmentVariable(selected.KeyVariable);
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new TranslationRequestException($"configure {selected.KeyVariable}");
        }

        var translated = new List<string>(values.Count);
        foreach (var batch in values.Chunk(25))
        {
            using var request = CreateRequest(selected, batch, language, key);
            try
            {
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var result = await response.Content.ReadFromJsonAsync<JsonDocument>(
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                var root = result!.RootElement;
                var items = selected.Id switch
                {
                    "azure" => root,
                    "deepl-free" or "deepl-pro" => root.GetProperty("translations"),
                    _ => root.GetProperty("data").GetProperty("translations")
                };
                if (items.GetArrayLength() != batch.Length)
                {
                    throw new TranslationRequestException("the service returned an unexpected number of results");
                }

                foreach (var item in items.EnumerateArray())
                {
                    var value = selected.Id switch
                    {
                        "azure" => item.GetProperty("translations")[0].GetProperty("text"),
                        "deepl-free" or "deepl-pro" => item.GetProperty("text"),
                        _ => item.GetProperty("translatedText")
                    };
                    translated.Add(value.GetString()
                        ?? throw new TranslationRequestException("the service returned an empty result"));
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException or KeyNotFoundException ||
                                              exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new TranslationRequestException("the service request did not complete successfully", exception);
            }
        }

        return translated;
    }

    private async Task<IReadOnlyList<string>> TranslateWithAiAsync(string targetId, IReadOnlyList<string> values,
        string language, CancellationToken cancellationToken)
    {
        var api = aiText ?? throw new TranslationRequestException("the selected AI backend is unavailable");
        var targetLanguage = CultureInfo.GetCultureInfo(language).EnglishName;
        var instructions = $"Translate the supplied plain text to {targetLanguage}. Return only the translation.";
        var translated = new List<string>(values.Count);
        foreach (var value in values)
        {
            var result = await api.GenerateTextAsync(new AiTextRequest(targetId, instructions, value),
                cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(result))
            {
                throw new TranslationRequestException("the selected AI backend returned an empty result");
            }

            translated.Add(result);
        }

        return translated;
    }

    private HttpRequestMessage CreateRequest(TranslationBackend selected, string[] batch, string language, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, selected.Id switch
        {
            "azure" => "https://api.cognitive.microsofttranslator.com/translate?api-version=3.0&to=" +
                       Uri.EscapeDataString(language),
            "deepl-free" => "https://api-free.deepl.com/v2/translate",
            "deepl-pro" => "https://api.deepl.com/v2/translate",
            _ => "https://translation.googleapis.com/language/translate/v2"
        });
        switch (selected.Id)
        {
            case "azure":
                request.Headers.Add("Ocp-Apim-Subscription-Key", key);
                var region = getEnvironmentVariable("SKYCD_AZURE_TRANSLATOR_REGION");
                if (!string.IsNullOrWhiteSpace(region))
                {
                    request.Headers.Add("Ocp-Apim-Subscription-Region", region);
                }

                request.Content = JsonContent.Create(batch.Select(value => new { Text = value }).ToArray(),
                    options: new JsonSerializerOptions());
                break;
            case "deepl-free":
            case "deepl-pro":
                request.Headers.Add("Authorization", "DeepL-Auth-Key " + key);
                request.Content = JsonContent.Create(new { text = batch, target_lang = language.ToUpperInvariant() });
                break;
            default:
                request.Headers.Add("x-goog-api-key", key);
                request.Content = JsonContent.Create(new { q = batch, target = language, format = "text" });
                break;
        }

        return request;
    }
}
